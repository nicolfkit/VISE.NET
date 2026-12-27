// VISE 2b9fe256 sandbox_toys.cpp (letilav0, MIT): per-tick effects and cleanup.
using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Objects;

internal sealed partial class Sandbox
{
    private const int MaxHeld = 60, TornadoLevels = 4, HoleCore = 8, HoleRing = 10, HoleSparks = 6;
    private static readonly uint PtfxAsset = 0xC27BFEA1, FxSmoke = Hash("veh_engine_smoke_plane"),
        FxDownwash = Hash("veh_air_downwash_dirt"), FxSparks = Hash("ent_amb_electric_sparks_lrg"),
        FxCrackle = Hash("ent_amb_electric_crackle"), FxBurst = Hash("ent_anm_electric_sparks_burst_loop"),
        FxBonfire = Hash("ent_amb_fire_bonfire"), FxTorch = Hash("ent_amb_fire_torch");

    private static uint Hash(string name) => ViseContext.Joaat(name);

    private sealed class Floater { internal NativeHandle Entity; internal float BaseZ; internal double Kicked; internal bool Ped; }
    private sealed class Caught { internal NativeHandle Entity; internal bool Ped; internal double Kicked, Until; }
    private sealed class Emitter { internal int Handle; internal uint Fx; internal float Scale; internal float[] Seed = []; }
    private sealed class Punched
    {
        internal NativeHandle Entity; internal Vector3 Direction; internal double Hit, Kicked, Thrown; internal bool Ped;
    }

    private double _clock, _fieldNext, _invertNext, _tornadoScan, _tornadoRetarget, _holeScan, _lastShot = -10,
        _slamFrom = -1, _slamSafeUntil, _slamArmedUntil, _ejectFrom = -1, _ejectSafeFrom, _blowAt, _quakeNext,
        _quakeCamera, _lowGravScan, _chainNext, _meteorNext, _fireNext, _igniteNext, _gunNext;
    private bool _tornadoPlaced, _holePlaced, _slamInvincible, _ejectInvincible;
    private Vector3 _tornadoPosition, _tornadoTarget, _holePosition;
    private int _swallowed, _tornadoArms;
    private NativeHandle _ejectVehicle, _blowVehicle;
    private readonly List<Floater> _floaters = [];
    private readonly List<Caught> _tornadoCaught = [], _holeCaught = [], _gunFloaters = [];
    private readonly List<(NativeHandle Entity, double Until)> _flung = [], _fuses = [];
    private readonly List<Emitter> _tornadoEmitters = [], _holeEmitters = [];
    private readonly List<Punched> _punched = [];
    private Dictionary<NativeHandle, int> _health = [];
    private List<NativeHandle> _lowGravVehicles = [];
    private HashSet<NativeHandle> _chainAlive = [];
    private readonly List<(Vector3 Position, double Born, int Fx)> _fires = [];
    private readonly List<(Vector3 Position, double Born)> _firePath = [];
    private readonly List<(NativeHandle Ped, double Lit, int Fx)> _lit = [];
    private readonly HashSet<NativeHandle> _frozen = [];

    private static float Random() => System.Random.Shared.NextSingle();
    private static float Signed(float magnitude) => (Random() * 2 - 1) * magnitude;
    private static Vector3 RingOffset(float min, float max)
    {
        float angle = Random() * MathF.Tau, distance = min + (max - min) * MathF.Sqrt(Random());
        return new(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance, 0);
    }

    private bool Busy => ActiveCount > 0 || _floaters.Count > 0 || _tornadoCaught.Count > 0 || _tornadoEmitters.Count > 0 ||
        _tornadoPlaced || _holeCaught.Count > 0 || _holeEmitters.Count > 0 || _holePlaced || _punched.Count > 0 ||
        _health.Count > 0 || _slamArmedUntil > 0 || _slamFrom >= 0 || _slamInvincible || _ejectFrom >= 0 || _blowAt > 0 ||
        _ejectInvincible || _lowGravVehicles.Count > 0 || _fuses.Count > 0 || _chainAlive.Count > 0 || _fires.Count > 0 ||
        _firePath.Count > 0 || _lit.Count > 0 || _gunFloaters.Count > 0 || _frozen.Count > 0;

    public void Tick(double seconds)
    {
        _clock += seconds;
        if (!Busy) return;
        var ped = _menu.Player();
        if (!_menu.Entities.Position(ped, out var me)) return;
        var vehicle = _menu.Entities.Vehicle(ped);
        float step = (float)Math.Clamp(seconds, 0, .1);
        if (_field && _clock >= _fieldNext)
        {
            _fieldNext = _clock + .1;
            foreach (var n in Around(ped, me, me, _fieldRadius, _fieldRadius, _fieldRadius, _fieldAffect, false))
                Push(n.Entity, Away(n.Position, me, _fieldRadius, _fieldStrength, .15f));
        }
        TickInverter(ped, me);
        TickTornado(ped, me, step);
        TickHole(ped, me);
        TickPunch(ped, me);
        TickSlam(ped, me, vehicle, step);
        TickEject(ped);
        TickQuake(ped, me, vehicle);
        TickLowGravity(ped, me, vehicle, seconds);
        TickExplosions(ped, me, vehicle);
        TickFire(ped, me, vehicle);
        TickGuns(ped, vehicle);
    }

    private void DropFloaters()
    {
        foreach (var f in _floaters)
            if (Live(f.Entity)) Gravity(f.Entity, true);
        _floaters.Clear();
    }

    private void TickInverter(NativeHandle ped, Vector3 me)
    {
        if (!_inverter)
        {
            DropFloaters();
            return;
        }
        if (_clock < _invertNext) return;
        _invertNext = _clock + .1;
        _floaters.RemoveAll(f => !Live(f.Entity));
        foreach (var n in Around(ped, me, me, _invertRadius, _invertRadius, _invertRadius, _invertAffect, false))
        {
            if (_floaters.Count >= MaxHeld) break;
            if (_floaters.Exists(f => f.Entity == n.Entity)) continue;
            bool isPed = Is(IS_ENTITY_A_PED, n.Entity);
            Gravity(n.Entity, false);
            if (isPed) C.Call(SET_PED_CAN_RAGDOLL, n.Entity, true);
            Push(n.Entity, new(0, 0, _invertLift));
            _floaters.Add(new() { Entity = n.Entity, BaseZ = n.Position.Z, Kicked = _clock, Ped = isPed });
        }
        foreach (var f in _floaters)
        {
            float z = Coords(f.Entity).Z;
            bool top = z >= f.BaseZ + _invertCeiling, low = z < f.BaseZ + .5f;
            if (!f.Ped)
            {
                if (top) Velocity(f.Entity, Vector3.Zero);
                else if (low && _clock - f.Kicked > .6)
                {
                    Push(f.Entity, new(0, 0, _invertLift));
                    f.Kicked = _clock;
                }
            }
            else if (low && !Is(IS_PED_RAGDOLL, f.Entity) && _clock - f.Kicked > .6)
            {
                Push(f.Entity, new(0, 0, _invertLift));
                f.Kicked = _clock;
            }
            else Velocity(f.Entity, new(0, 0, top ? 0 : _invertLift));
        }
    }

    private void Catch(List<Caught> list, List<(NativeHandle Entity, Vector3 Position, float Distance)> found)
    {
        foreach (var n in found)
        {
            if (list.Count >= MaxHeld) return;
            if (list.Exists(c => c.Entity == n.Entity)) continue;
            bool isPed = Is(IS_ENTITY_A_PED, n.Entity);
            if (isPed) C.Call(SET_PED_CAN_RAGDOLL, n.Entity, true);
            list.Add(new() { Entity = n.Entity, Ped = isPed });
        }
    }

    // Peds only take a velocity once they ragdoll, so an upright one is knocked over first.
    private void Steer(Caught c, Vector3 velocity)
    {
        if (!Live(c.Entity) || !Entities.Finite(velocity)) return;
        if (c.Ped && !Is(IS_PED_RAGDOLL, c.Entity))
        {
            if (_clock - c.Kicked <= .6) return;
            Push(c.Entity, new(velocity.X * .3f, velocity.Y * .3f, 6));
            c.Kicked = _clock;
            return;
        }
        C.Call(FREEZE_ENTITY_POSITION, c.Entity, false);
        Velocity(c.Entity, velocity);
    }

    private void ReleaseCaught(List<Caught> list)
    {
        foreach (var c in list)
            if (Live(c.Entity)) Gravity(c.Entity, true);
        list.Clear();
    }

    private bool PtfxReady()
    {
        if (C.Call(HAS_NAMED_PTFX_ASSET_LOADED, PtfxAsset).Bool) return true;
        C.Call(REQUEST_NAMED_PTFX_ASSET, PtfxAsset);
        return false;
    }

    private int StartAt(uint fx, Vector3 at, float scale)
    {
        if (!Entities.Finite(at) || !PtfxReady()) return 0;
        C.Call(USE_PARTICLE_FX_ASSET, PtfxAsset);
        return C.Call(START_PTFX_LOOPED_AT_COORD, fx, at, Vector3.Zero, scale, false, false, false, false, 0).Int32;
    }

    private void StopFx(int handle)
    {
        if (handle > 0) C.Call(STOP_PARTICLE_FX_LOOPED, handle, false);
    }

    private void StopEmitters(List<Emitter> set)
    {
        foreach (var e in set)
        {
            if (e.Handle <= 0) continue;
            StopFx(e.Handle);
            C.Call(REMOVE_PARTICLE_FX, e.Handle, false);
        }
        set.Clear();
    }

    private static Emitter NewEmitter(uint fx, float scale) =>
        new() { Fx = fx, Scale = scale, Seed = [Random(), Random(), Random(), Random()] };

    private void Place(Emitter e, Vector3 at)
    {
        if (!Entities.Finite(at)) return;
        if (e.Handle > 0 && !C.Call(DOES_PARTICLE_FX_LOOPED_EXIST, e.Handle).Bool) e.Handle = 0;
        if (e.Handle <= 0) e.Handle = StartAt(e.Fx, at, e.Scale);
        else C.Call(SET_PARTICLE_FX_LOOPED_OFFSETS, e.Handle, at, Vector3.Zero);
    }

    private void TickTornado(NativeHandle ped, Vector3 me, float step)
    {
        if (!_tornado)
        {
            ReleaseCaught(_tornadoCaught);
            StopEmitters(_tornadoEmitters);
            _flung.Clear();
            _tornadoPlaced = false;
            return;
        }
        if (!_tornadoPlaced)
        {
            var direction = CameraDirection();
            var flat = new Vector2(direction.X, direction.Y);
            flat = flat.Length() < .1f ? Vector2.UnitY : Vector2.Normalize(flat);
            var ahead = me + new Vector3(flat.X * 40, flat.Y * 40, 0);
            _tornadoPosition = _tornadoTarget = ahead with { Z = GroundZ(ahead, me.Z) };
            _tornadoPlaced = true;
        }
        if (_tornadoMove == 0 && (_clock >= _tornadoRetarget || Vector3.Distance(_tornadoPosition, _tornadoTarget) < 3))
        {
            var offset = RingOffset(0, 60);
            _tornadoTarget = new(me.X + offset.X, me.Y + offset.Y, me.Z);
            _tornadoRetarget = _clock + 8;
        }
        else if (_tornadoMove == 1) _tornadoTarget = me;
        var move = Vector3.Zero;
        var delta = new Vector2(_tornadoTarget.X - _tornadoPosition.X, _tornadoTarget.Y - _tornadoPosition.Y);
        if (_tornadoMove != 2 && delta.Length() > 1)
        {
            delta = Vector2.Normalize(delta) * _tornadoSpeed;
            move = new(delta.X, delta.Y, 0);
            _tornadoPosition += move * step;
        }
        if (_clock >= _tornadoScan)
        {
            _tornadoScan = _clock + .1;
            _tornadoPosition.Z = GroundZ(_tornadoPosition, _tornadoPosition.Z);
            _flung.RemoveAll(f => _clock > f.Until || !Live(f.Entity));
            var found = Around(ped, me, _tornadoPosition, _tornadoRadius, 5, _tornadoHeight, _tornadoAffect, true);
            found.RemoveAll(n => _flung.Exists(f => f.Entity == n.Entity));
            Catch(_tornadoCaught, found);
        }
        for (int i = _tornadoCaught.Count - 1; i >= 0; i--)
        {
            var c = _tornadoCaught[i];
            if (!Live(c.Entity))
            {
                _tornadoCaught.RemoveAt(i);
                continue;
            }
            var position = Coords(c.Entity);
            var radial = new Vector2(position.X - _tornadoPosition.X, position.Y - _tornadoPosition.Y);
            float length = radial.Length(), height = position.Z - _tornadoPosition.Z;
            if (length < .3f) (radial, length) = (Vector2.UnitX, 1);
            else radial /= length;
            if (length > _tornadoRadius * 1.6f || height > _tornadoHeight)
            {
                if (height > _tornadoHeight)
                {
                    Velocity(c.Entity, new(radial.X * _tornadoSpin * .8f, radial.Y * _tornadoSpin * .8f, 4));
                    _flung.Add((c.Entity, _clock + 4));
                }
                Gravity(c.Entity, true);
                _tornadoCaught.RemoveAt(i);
                continue;
            }
            float ring = _tornadoRadius * (.25f + .6f * Math.Clamp(height / _tornadoHeight, 0, 1));
            float pull = Math.Clamp((ring - length) * 1.5f, -_tornadoSpin * .5f, _tornadoSpin * .5f);
            Steer(c, new(-radial.Y * _tornadoSpin + radial.X * pull + move.X,
                radial.X * _tornadoSpin + radial.Y * pull + move.Y, _tornadoLift));
        }
        DrawTornado();
    }

    private void DrawTornado()
    {
        if (!_tornadoFx)
        {
            StopEmitters(_tornadoEmitters);
            return;
        }
        float across = Math.Clamp(_tornadoRadius, 3, 60) * 2;
        int arms = Math.Clamp((int)MathF.Round(5 * MathF.Pow(3, (across - 10) / 10)), 3, 15);
        if (arms != _tornadoArms) StopEmitters(_tornadoEmitters);
        static float Share(int level) => .04f + .86f * level / (TornadoLevels - 1);
        if (_tornadoEmitters.Count == 0)
        {
            _tornadoArms = arms;
            for (int i = 0; i < arms * TornadoLevels; i++)
                _tornadoEmitters.Add(NewEmitter(FxSmoke, 2 + 1.5f * Share(i % TornadoLevels)));
            _tornadoEmitters.Add(NewEmitter(FxDownwash, Math.Max(1, _tornadoRadius / 8)));
        }
        float t = (float)_clock, band = _tornadoHeight * .86f / (TornadoLevels - 1);
        for (int i = 0; i < arms * TornadoLevels; i++)
        {
            int arm = i / TornadoLevels, level = i % TornadoLevels;
            float share = Share(level), ring = _tornadoRadius * (.25f + .6f * share);
            float angle = t * _tornadoSpin / Math.Max(ring, 1) + arm * MathF.Tau / arms + share * 2;
            float sway = MathF.Sin(t * .9f + share * 3) * _tornadoRadius * .12f * share;
            float bob = MathF.Sin(t * 1.3f + arm * 2.399963f + level * 1.1f) * band * .5f;
            Place(_tornadoEmitters[i], _tornadoPosition + new Vector3(MathF.Cos(angle) * ring + sway,
                MathF.Sin(angle) * ring, Math.Max(share * _tornadoHeight + bob, 1)));
        }
        Place(_tornadoEmitters[^1], _tornadoPosition + new Vector3(0, 0, .5f));
    }

    private void TickHole(NativeHandle ped, Vector3 me)
    {
        if (!_hole)
        {
            ReleaseCaught(_holeCaught);
            StopEmitters(_holeEmitters);
            _holePlaced = false;
            return;
        }
        if (!_holePlaced)
        {
            if (!Aim(ped, out var hit, out _))
            {
                hit = C.Call(GET_GAMEPLAY_CAM_COORD).Vector + CameraDirection() * 40;
                hit.Z = GroundZ(hit, me.Z);
            }
            _holePosition = hit + new Vector3(0, 0, 8);
            _holePlaced = true;
        }
        if (_clock >= _holeScan)
        {
            _holeScan = _clock + .1;
            Catch(_holeCaught, Around(ped, me, _holePosition, _holeRadius, _holeRadius, _holeRadius, _holeAffect, true));
        }
        float core = Math.Clamp(_holeCore, .5f, _holeRadius * .5f);
        for (int i = _holeCaught.Count - 1; i >= 0; i--)
        {
            var c = _holeCaught[i];
            if (!Live(c.Entity))
            {
                _holeCaught.RemoveAt(i);
                continue;
            }
            var offset = _holePosition - Coords(c.Entity);
            float distance = offset.Length();
            if (distance > _holeRadius * 1.3f)
            {
                Gravity(c.Entity, true);
                _holeCaught.RemoveAt(i);
            }
            else if (distance < core)
            {
                if (_holeSwallow && !Is(IS_ENTITY_A_MISSION_ENTITY, c.Entity) && (!c.Ped || !Is(IS_PED_A_PLAYER, c.Entity)))
                {
                    C.Call(DELETE_ENTITY_DEFERRED, c.Entity);
                    _swallowed++;
                    _holeCaught.RemoveAt(i);
                    continue;
                }
                Gravity(c.Entity, false);
                Velocity(c.Entity, offset);
            }
            else
            {
                var u = offset / distance;
                float speed = _holePull * (.4f + .6f * (1 - Math.Min(1, distance / _holeRadius))) + 2;
                float swirl = speed * _holeSwirl;
                Steer(c, new(u.X * speed - u.Y * swirl, u.Y * speed + u.X * swirl, u.Z * speed));
            }
        }
        DrawHole();
    }

    private void DrawHole()
    {
        if (!_holeFx)
        {
            StopEmitters(_holeEmitters);
            return;
        }
        if (_holeEmitters.Count == 0)
        {
            for (int i = 0; i < HoleCore; i++) _holeEmitters.Add(NewEmitter(FxSmoke, 1.5f + _holeCore * .4f));
            for (int i = 0; i < HoleRing; i++)
                _holeEmitters.Add(NewEmitter(i % 3 == 2 ? FxSparks : FxSmoke, i % 3 == 2 ? 1.5f : 2));
            _holeEmitters.Add(NewEmitter(FxCrackle, 1 + _holeCore * .3f));
            _holeEmitters.Add(NewEmitter(FxBurst, 1 + _holeCore * .3f));
            for (int i = 0; i < HoleSparks; i++) _holeEmitters.Add(NewEmitter(i % 2 != 0 ? FxBurst : FxSparks, 2.5f));
        }
        float t = (float)_clock;
        var center = _holePosition;
        for (int i = 0; i < HoleCore; i++)
        {
            var r = _holeEmitters[i].Seed;
            float radius = _holeCore * (.4f + .3f * r[0]), a = t * (4 + 3 * r[1]) + r[2] * MathF.Tau;
            float tilt = r[3] * MathF.PI, turn = r[0] * MathF.Tau;
            float x = MathF.Cos(a) * radius, y = MathF.Sin(a) * radius * MathF.Cos(tilt);
            Place(_holeEmitters[i], center + new Vector3(x * MathF.Cos(turn) - y * MathF.Sin(turn),
                x * MathF.Sin(turn) + y * MathF.Cos(turn), MathF.Sin(a) * radius * MathF.Sin(tilt)));
        }
        float ring = _holeCore * 2.5f + 2;
        for (int i = 0; i < HoleRing; i++)
        {
            var e = _holeEmitters[HoleCore + i];
            float radius = ring * (.75f + .5f * e.Seed[0]);
            float a = t * 2.2f * ring / radius + i * MathF.Tau / HoleRing + e.Seed[1];
            Place(e, center + new Vector3(MathF.Cos(a) * radius, MathF.Sin(a) * radius,
                MathF.Sin(a * 2 + t + e.Seed[2] * MathF.Tau) * .6f));
        }
        Place(_holeEmitters[HoleCore + HoleRing], center);
        Place(_holeEmitters[HoleCore + HoleRing + 1], center);
        for (int i = 0; i < HoleSparks; i++)
        {
            var e = _holeEmitters[HoleCore + HoleRing + 2 + i];
            float a = t * (.6f + e.Seed[0]) + i * MathF.Tau / HoleSparks, b = (e.Seed[1] - .5f) * 2.4f;
            Place(e, center + new Vector3(MathF.Cos(a) * MathF.Cos(b), MathF.Sin(a) * MathF.Cos(b), MathF.Sin(b)) *
                (_holeCore * 1.1f));
        }
        float flicker = .75f + .25f * MathF.Sin(t * 23) * MathF.Sin(t * 7);
        C.Call(DRAW_LIGHT_WITH_RANGE, center, 150, 60, 255, _holeCore * 8 + 15, 250 * flicker);
    }

    private void TickPunch(NativeHandle ped, Vector3 me)
    {
        if (_punch && Is(IS_PED_SHOOTING, ped)) _lastShot = _clock;
        for (int i = _punched.Count - 1; i >= 0; i--)
        {
            var p = _punched[i];
            bool done = !Live(p.Entity) || _clock - p.Hit > 1.6;
            if (!done && p.Thrown == 0)
            {
                if (!p.Ped || Is(IS_PED_RAGDOLL, p.Entity) || _clock - p.Hit > 1.2) p.Thrown = _clock;
                else if (_clock - p.Kicked > .25)
                {
                    Push(p.Entity, new(p.Direction.X * 4, p.Direction.Y * 4, 6));
                    p.Kicked = _clock;
                }
            }
            if (!done && p.Thrown > 0)
            {
                Velocity(p.Entity, new(p.Direction.X * _punchSpeed, p.Direction.Y * _punchSpeed, _punchSpeed * _punchUp));
                done = _clock - p.Thrown > .2;
            }
            if (done) _punched.RemoveAt(i);
        }
        if (!_punch)
        {
            _health.Clear();
            return;
        }
        bool melee = Is(IS_PED_IN_MELEE_COMBAT, ped);
        var target = C.Call(GET_MELEE_TARGET_FOR_PED, ped).Handle;
        var seen = new Dictionary<NativeHandle, int>();
        var near = Around(ped, me, me, 8, 8, 8, All, false);
        foreach (var n in near)
        {
            if (n.Distance > 6) continue;
            int health = C.Call(GET_ENTITY_HEALTH, n.Entity).Int32;
            int before = _health.GetValueOrDefault(n.Entity, health);
            seen[n.Entity] = health;
            if (health >= before || !C.Call(HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, n.Entity, ped, true, false).Bool ||
                (!melee && n.Entity != target && !(n.Distance < 3 && _clock - _lastShot > .5))) continue;
            C.Call(CLEAR_ENTITY_LAST_DAMAGE_ENTITY, n.Entity);
            if (!_punched.Exists(p => p.Entity == n.Entity))
            {
                var direction = new Vector2(n.Position.X - me.X, n.Position.Y - me.Y);
                direction = direction.Length() < .05f ? Vector2.UnitY : Vector2.Normalize(direction);
                bool isPed = Is(IS_ENTITY_A_PED, n.Entity);
                if (isPed) C.Call(SET_PED_CAN_RAGDOLL, n.Entity, true);
                _punched.Add(new()
                {
                    Entity = n.Entity, Direction = new(direction.X, direction.Y, 0), Hit = _clock,
                    Kicked = isPed ? 0 : _clock, Ped = isPed
                });
            }
            if (_punchWave)
                foreach (var other in near)
                    if (other.Entity != n.Entity && Vector3.Distance(other.Position, n.Position) <= 6)
                        Push(other.Entity, Away(other.Position, n.Position, 6, _punchSpeed * 1.2f, .4f));
        }
        _health = seen;
    }

    private void TickSlam(NativeHandle ped, Vector3 me, NativeHandle vehicle, float step)
    {
        if (_slamArmedUntil > 0)
        {
            if (_clock > _slamArmedUntil || vehicle.IsValid) _slamArmedUntil = 0;
            else if (Airborne(ped, me)) BeginSlam(ped);
        }
        if (_slamFrom >= 0)
        {
            double t = _clock - _slamFrom;
            bool floor = FloorUnder(me, ped, out float z);
            if ((floor && me.Z - z < 1.3f) || (t > .3 && !Is(IS_ENTITY_IN_AIR, ped)) || t > 6)
            {
                _slamFrom = -1;
                _slamSafeUntil = _clock + .6;
                foreach (var n in Around(ped, me, me, _slamRadius, _slamRadius, _slamRadius, All, false))
                    Push(n.Entity, Away(n.Position, me, _slamRadius, _slamStrength, .5f));
                C.Call(SHAKE_GAMEPLAY_CAM, Jolt, 1.5f);
                if (_slamBlast) Explode(me - new Vector3(0, 0, .8f), 0, 1, true, false, 1);
            }
            else
            {
                float next = me.Z - _slamSpeed * step;
                if (floor) next = Math.Max(next, z + 1);
                C.Call(SET_ENTITY_COORDS_NO_OFFSET, ped, me with { Z = next }, false, false, false, -1f);
                Velocity(ped, new(0, 0, -_slamSpeed));
            }
        }
        if (_slamInvincible && _slamFrom < 0 && _clock > _slamSafeUntil)
        {
            _slamInvincible = false;
            Invincible(ped, false);
        }
    }

    private void TickEject(NativeHandle ped)
    {
        if (_ejectFrom >= 0)
        {
            double t = _clock - _ejectFrom;
            if (t < .4) Velocity(ped, new(0, 0, _ejectSpeed * (float)Math.Min(1, .4 + t / .1 * .6)));
            else if (t > 1)
            {
                if (Live(_ejectVehicle)) Collide(ped, _ejectVehicle, false);
                (_ejectFrom, _ejectVehicle) = (-1, default);
            }
        }
        if (_blowAt > 0 && _clock >= _blowAt)
        {
            _blowAt = 0;
            if (Live(_blowVehicle)) C.Call(EXPLODE_VEHICLE, _blowVehicle, true, false, default(NativeHandle));
            _blowVehicle = default;
        }
        double since = _clock - _ejectSafeFrom;
        if (_ejectInvincible && since > 1 && (!Is(IS_ENTITY_IN_AIR, ped) || since > 20))
        {
            _ejectInvincible = false;
            Invincible(ped, false);
        }
    }

    private void TickQuake(NativeHandle ped, Vector3 me, NativeHandle vehicle)
    {
        if (!_quake) return;
        if (_clock >= _quakeCamera)
        {
            _quakeCamera = _clock + .35 + Random() * .3;
            C.Call(SHAKE_GAMEPLAY_CAM, Jolt, .15f * _quakeStrength);
        }
        if (_clock < _quakeNext) return;
        _quakeNext = _clock + .12 + Random() * .12;
        foreach (var n in Around(ped, me, me, _quakeRadius, _quakeRadius, _quakeRadius, All, false))
        {
            float k = _quakeStrength * (1 - .6f * n.Distance / Math.Max(_quakeRadius, 1));
            if (Is(IS_ENTITY_A_PED, n.Entity))
            {
                if (Is(IS_PED_A_PLAYER, n.Entity) || C.Call(IS_PED_IN_ANY_VEHICLE, n.Entity, false, false, false).Bool ||
                    Random() * 1000 >= k * 6) continue;
                C.Call(SET_PED_CAN_RAGDOLL, n.Entity, true);
                Push(n.Entity, new(Signed(k * .8f), Signed(k * .8f), k * .9f));
            }
            else if (System.Random.Shared.Next(3) == 0)
                Push(n.Entity, new(Signed(k * .35f), Signed(k * .35f), k * (.2f + Random() * .4f)));
        }
        if (_quakeOwn && Live(vehicle) && System.Random.Shared.Next(3) == 0)
            Push(vehicle, new(Signed(_quakeStrength * .3f), Signed(_quakeStrength * .3f),
                _quakeStrength * (.2f + Random() * .4f)));
    }

    private void RestoreLowGravity()
    {
        foreach (var v in _lowGravVehicles)
            if (Live(v)) Gravity(v, true);
        _lowGravVehicles.Clear();
    }

    private void TickLowGravity(NativeHandle ped, Vector3 me, NativeHandle vehicle, double seconds)
    {
        if (!_lowGrav)
        {
            RestoreLowGravity();
            return;
        }
        if (_clock >= _lowGravScan)
        {
            _lowGravScan = _clock + .5;
            var want = new List<NativeHandle>();
            if (_lowGravScope != 2 && Live(vehicle)) want.Add(vehicle);
            if (_lowGravScope != 0)
                want.AddRange(Around(ped, me, me, 120, 120, 120, VehiclesOnly, false).Select(n => n.Entity));
            foreach (var v in _lowGravVehicles.Except(want))
                if (Live(v)) Gravity(v, true);
            foreach (var v in want.Except(_lowGravVehicles)) Gravity(v, false);
            _lowGravVehicles = want;
        }
        // Script gravity is on or off, so the kept share is applied as a downward impulse.
        float down = 9.8f * (_lowGravPercent / 100) * (float)Math.Clamp(seconds, 0, .1);
        if (down > 0)
            foreach (var v in _lowGravVehicles) Push(v, new(0, 0, -down));
    }

    private void TickExplosions(NativeHandle ped, Vector3 me, NativeHandle vehicle)
    {
        for (int i = _fuses.Count - 1; i >= 0; i--)
        {
            var (target, at) = _fuses[i];
            if (_clock < at) continue;
            if (Live(target) && !Is(IS_ENTITY_DEAD, target) && target != vehicle)
                C.Call(EXPLODE_VEHICLE, target, true, false, default(NativeHandle));
            _fuses.RemoveAt(i);
        }
        if (!_chain) _chainAlive.Clear();
        else if (_clock >= _chainNext)
        {
            _chainNext = _clock + .1;
            var alive = new HashSet<NativeHandle>();
            var blasts = new List<Vector3>();
            foreach (var n in Around(ped, me, me, 150, 150, 150, VehiclesOnly, false))
                if (!Is(IS_ENTITY_DEAD, n.Entity)) alive.Add(n.Entity);
                else if (_chainAlive.Contains(n.Entity)) blasts.Add(n.Position);
            foreach (var blast in blasts)
                foreach (var v in alive)
                    if (_menu.Entities.Position(v, out var p) && Vector3.Distance(p, blast) <= _chainRadius &&
                        !_fuses.Exists(f => f.Entity == v))
                        _fuses.Add((v, _clock + _chainDelay * (.6 + .8 * Random())));
            _chainAlive = alive;
        }
        if (_meteor && _clock >= _meteorNext)
        {
            _meteorNext = _clock + 1 / Math.Max(_meteorRate, .1f);
            var at = me + RingOffset(_meteorSafe, _meteorRadius);
            at.Z = GroundZ(at, me.Z);
            Explode(at, 0, 1, true, false, .4f);
        }
    }

    private void Extinguish(int index)
    {
        C.Call(STOP_FIRE_IN_RANGE, _fires[index].Position, 1.2f);
        StopFx(_fires[index].Fx);
        _fires.RemoveAt(index);
    }

    private void Extinguish()
    {
        while (_fires.Count > 0) Extinguish(0);
        _firePath.Clear();
    }

    private void TickFire(NativeHandle ped, Vector3 me, NativeHandle vehicle)
    {
        while (_fires.Count > 0 && (_clock - _fires[0].Born > _fireLifetime || _fires.Count > 30)) Extinguish(0);
        if (!_fire) _firePath.Clear();
        else if (_clock >= _fireNext)
        {
            _fireNext = _clock + .05;
            var here = Coords(vehicle.IsValid ? vehicle : ped);
            if (Entities.Finite(here))
            {
                _firePath.Add((here, _clock));
                _firePath.RemoveAll(p => _clock - p.Born > 1);
                float clear = vehicle.IsValid ? 5 : 2.5f;
                int spot = _firePath.FindLastIndex(p => Vector3.Distance(p.Position, here) >= clear);
                if (spot >= 0 && (_fires.Count == 0 ||
                    Vector3.Distance(_fires[^1].Position, _firePath[spot].Position) >= _fireSpacing))
                {
                    var at = _firePath[spot].Position;
                    at.Z = GroundZ(at, at.Z - 1);
                    C.Call(START_SCRIPT_FIRE, at, 25f, 0UL, 1f, 0);
                    _fires.Add((at, _clock, StartAt(FxBonfire, at, .6f)));
                }
            }
        }
        for (int i = _lit.Count - 1; i >= 0; i--)
            if (!Live(_lit[i].Ped) || _clock - _lit[i].Lit > 6)
            {
                StopFx(_lit[i].Fx);
                _lit.RemoveAt(i);
            }
        if (!_ignition || _clock < _igniteNext) return;
        _igniteNext = _clock + .1;
        if (_fireproof && Is(IS_ENTITY_ON_FIRE, ped)) C.Call(STOP_ENTITY_FIRE, ped, true, true);
        bool driving = Live(vehicle);
        var origin = driving ? Coords(vehicle) : me;
        bool fast = driving && C.Call(GET_ENTITY_SPEED, vehicle).Float > 3;
        float radius = driving ? 8 : 3.5f;
        foreach (var n in Around(ped, me, origin, radius, radius, radius, PedsOnly, false))
        {
            if (_lit.Exists(l => l.Ped == n.Entity)) continue;
            bool touched = driving
                ? C.Call(IS_ENTITY_TOUCHING_ENTITY, vehicle, n.Entity).Bool || (fast && n.Distance < 3)
                : n.Distance <= 1.5f;
            if (!touched) continue;
            C.Call(START_ENTITY_FIRE, n.Entity, 0f, 0, 0);
            int fx = 0;
            if (PtfxReady())
            {
                C.Call(USE_PARTICLE_FX_ASSET, PtfxAsset);
                fx = C.Call(START_PTFX_LOOPED_ON_ENTITY, FxTorch, n.Entity, new Vector3(0, 0, .2f), Vector3.Zero,
                    2f, false, false, false, false, 0).Int32;
            }
            _lit.Add((n.Entity, _clock, fx));
        }
    }

    private void Unfreeze()
    {
        foreach (var h in _frozen)
            if (Live(h)) C.Call(FREEZE_ENTITY_POSITION, h, false);
        _frozen.Clear();
    }

    private void TickGuns(NativeHandle ped, NativeHandle vehicle)
    {
        if ((_freezeGun || _gravityGun) && _clock >= _gunNext && Is(IS_PED_SHOOTING, ped))
        {
            _gunNext = _clock + .15;
            if (Aim(ped, out _, out var target) && Live(target) && target != ped && target != vehicle &&
                !Npcs.Bodyguards.Tracked(_menu, target))
            {
                bool isPed = Is(IS_ENTITY_A_PED, target);
                if (isPed || Is(IS_ENTITY_A_VEHICLE, target) || Is(IS_ENTITY_AN_OBJECT, target))
                {
                    if (_freezeGun)
                    {
                        if (_frozen.Remove(target)) C.Call(FREEZE_ENTITY_POSITION, target, false);
                        else
                        {
                            Velocity(target, Vector3.Zero);
                            C.Call(FREEZE_ENTITY_POSITION, target, true);
                            _frozen.Add(target);
                        }
                    }
                    else if (_gunFloaters.Find(g => g.Entity == target) is { } held)
                        held.Until = _clock + _gravDuration;
                    else
                    {
                        if (isPed) C.Call(SET_PED_CAN_RAGDOLL, target, true);
                        C.Call(FREEZE_ENTITY_POSITION, target, false);
                        C.Call(SET_ENTITY_DYNAMIC, target, true);
                        Gravity(target, false);
                        _gunFloaters.Add(new() { Entity = target, Ped = isPed, Until = _clock + _gravDuration });
                    }
                }
            }
        }
        for (int i = _gunFloaters.Count - 1; i >= 0; i--)
        {
            var g = _gunFloaters[i];
            if (!Live(g.Entity) || _clock > g.Until)
            {
                if (Live(g.Entity)) Gravity(g.Entity, true);
                _gunFloaters.RemoveAt(i);
                continue;
            }
            double age = _gravDuration - (g.Until - _clock);
            Steer(g, new(0, 0, age < 1.5 ? _gravLift : _gravLift * .08f));
        }
        _frozen.RemoveWhere(h => !Live(h));
    }

    private void Shutdown()
    {
        _field = _inverter = _tornado = _hole = _punch = _quake = _lowGrav = _chain = _meteor = _fire = _ignition =
            _freezeGun = _gravityGun = false;
        if (C.CanInvokeNatives)
        {
            var ped = _menu.Player();
            if (ped.IsValid)
            {
                if (_slamInvincible || _ejectInvincible) Invincible(ped, false);
                if (_ejectFrom >= 0 && Live(_ejectVehicle)) Collide(ped, _ejectVehicle, false);
            }
            DropFloaters();
            ReleaseCaught(_tornadoCaught);
            StopEmitters(_tornadoEmitters);
            ReleaseCaught(_holeCaught);
            StopEmitters(_holeEmitters);
            RestoreLowGravity();
            Extinguish();
            foreach (var lit in _lit) StopFx(lit.Fx);
            Unfreeze();
            ReleaseCaught(_gunFloaters);
        }
        _floaters.Clear();
        _tornadoCaught.Clear();
        _holeCaught.Clear();
        _gunFloaters.Clear();
        _tornadoEmitters.Clear();
        _holeEmitters.Clear();
        _flung.Clear();
        _fuses.Clear();
        _punched.Clear();
        _health.Clear();
        _lowGravVehicles.Clear();
        _chainAlive.Clear();
        _fires.Clear();
        _firePath.Clear();
        _lit.Clear();
        _frozen.Clear();
        _tornadoPlaced = _holePlaced = _slamInvincible = _ejectInvincible = false;
        _slamFrom = _ejectFrom = -1;
        _slamArmedUntil = _blowAt = 0;
        _ejectVehicle = _blowVehicle = default;
    }

    public void Restore() => Shutdown();
}
