using System.Numerics;

namespace ViseMenu.Pages.Self;

// Port of upstream animal_controls_logic.hpp. No I/O.
internal static class AnimalLogic
{
    internal enum Species { Human, Bird, Aquatic, Quadruped }
    internal enum Size { Small, Medium, Large }
    internal enum FlightPhase { Grounded, Takeoff, Flying, Landing }
    internal enum AttackPhase { Idle, Pounce, Bite, Cooldown }
    internal enum DriftAction { None, ClearTasks, ClearImmediate }

    private const float Cruise = 2, Boost = 3, Land = 1, MinFlyHeight = 2;
    private const double FlyStep = .3, Bite = .7, Pounce = .85, AttackCooldown = .45, DriftIdle = .6;
    private const int PounceFrames = 3;

    internal readonly record struct Kind(Species Species, Size Size, bool CanFly);

    internal sealed class Session
    {
        internal FlightPhase Flight;
        internal double FlightStart, NextStep;
        internal bool ClimbPending;
        internal AttackPhase Attack;
        internal double Until, Started;
        internal bool Hit;
        internal int Frames;
        internal float PounceSpeed;
        internal int DriftStage;
        internal double DriftStageAt, LastInput;
    }

    internal struct Sense
    {
        internal float Forward, Yaw, Pitch;
        internal bool Boost, TakeoffEdge, LandEdge, AttackEdge, TargetValid, PlayerMoving, DriftInput,
            InAir, Ragdoll, Jumping, Swimming, InWater, GroundKnown;
        internal Vector3 Origin, TargetPosition;
        internal float CamYaw, CamPitch, Heading, GroundZ, TargetDistance, VerticalSpeed, HorizontalSpeed, MovedSinceBite;
    }

    internal struct Orders
    {
        internal bool FlightIssue, FlightClear, Face, Velocity, Charge, Damaged, AttackClear, Snap;
        internal float Speed, Heading;
        internal Vector3 Target, Impulse;
        internal int Damage;
        internal DriftAction Drift;
        internal string Hint;
    }

    internal static Kind Classify(string name)
    {
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        bool Starts(string part) => name.StartsWith(part, StringComparison.OrdinalIgnoreCase);
        if (!new[] { "crb_", "cra_", "crm_", "crr_", "crf_", "a_c_" }.Any(Starts))
            return new(Species.Human, Size.Medium, false);
        bool flightless = Has("chicken") || Has("dodo") || Has("peafowl") || Has("turkey");
        bool bird = Starts("crb_") || Has("parrot") || Has("goose") || Has("_bat_") || Has("fly_blow");
        bool water = Starts("crf_") || Has("whale") || Has("dolphin") || Has("manatee");
        var species = water ? Species.Aquatic : bird ? Species.Bird : Species.Quadruped;
        var size = Size.Medium;
        if (new[] { "bear", "panther", "tiger", "alligator", "crocodile", "caiman", "shark", "boar", "cattle",
                "horse", "whale", "manatee", "dolphin", "bobcat" }.Any(Has))
            size = Size.Large;
        if (new[] { "rat", "mouse", "squirrel", "frog", "toad", "crab", "crawfish", "lobster", "fly_", "tarantula",
                "chihuahua", "maltese", "yorkshire", "rabbit", "finch", "sparrow", "chickadee", "robin",
                "mockingbird" }.Any(Has))
            size = Size.Small;
        return new(species, size, species == Species.Bird && !flightless);
    }

    private static float Reach(Size size) => size == Size.Large ? 3.2f : size == Size.Small ? 1.4f : 2.4f;
    private static int DamageOf(Size size) => size == Size.Large ? 90 : size == Size.Small ? 10 : 45;
    private static float HeadingTo(Vector3 from, Vector3 to) => MathF.Atan2(-(to.X - from.X), to.Y - from.Y);

    private static Vector3 Ahead(Vector3 origin, float heading, float distance, float lift) =>
        new(origin.X - MathF.Sin(heading) * distance, origin.Y + MathF.Cos(heading) * distance, origin.Z + lift);

    private static void AboveGround(ref Vector3 target, in Sense sense)
    {
        if (sense.GroundKnown && target.Z < sense.GroundZ + MinFlyHeight) target.Z = sense.GroundZ + MinFlyHeight;
    }

    internal static Orders Evaluate(Session session, Kind kind, in Sense sense, double now)
    {
        var orders = new Orders();
        if (kind.CanFly) Fly(session, sense, now, ref orders);
        bool flying = session.Flight != FlightPhase.Grounded;
        Attack(session, kind, sense, now, ref orders);
        Drift(session, kind, sense, flying || session.Attack is AttackPhase.Pounce or AttackPhase.Bite, now, ref orders);
        orders.Hint = kind.CanFly && flying ? "Bird flight: W forward, A/D turn, Space/Ctrl pitch, Shift boost, X land"
            : kind.Species == Species.Aquatic && !sense.InWater ? "This animal needs water"
            : "Animal controls: R attack, Space jump";
        return orders;
    }

    private static void Fly(Session s, in Sense sense, double now, ref Orders orders)
    {
        if (sense.LandEdge && s.Flight is FlightPhase.Takeoff or FlightPhase.Flying)
        {
            s.Flight = FlightPhase.Landing;
            s.FlightStart = s.NextStep = now;
            s.ClimbPending = false;
        }
        if (sense.TakeoffEdge && s.Flight == FlightPhase.Grounded)
        {
            s.Flight = FlightPhase.Takeoff;
            s.FlightStart = s.NextStep = now;
            s.ClimbPending = true;
        }
        if (s.Flight == FlightPhase.Grounded || now < s.NextStep) return;

        if (s.Flight == FlightPhase.Takeoff && !sense.InAir && now - s.FlightStart is > 1.2 and < 1.6)
        {
            s.Flight = FlightPhase.Grounded;
            s.ClimbPending = false;
            s.NextStep = now + FlyStep;
            orders.FlightClear = true;
            return;
        }
        s.NextStep = now + FlyStep;
        if (s.Flight == FlightPhase.Landing)
        {
            float drop = sense.Origin.Z - (sense.GroundKnown ? sense.GroundZ : sense.Origin.Z - 18);
            if (!sense.InAir || drop < .8f || now - s.FlightStart > 8)
            {
                s.Flight = FlightPhase.Grounded;
                s.ClimbPending = false;
                orders.FlightClear = true;
                return;
            }
            orders.Target = Ahead(sense.Origin, sense.CamYaw, 4, -Math.Clamp(drop * .45f, 1.2f, 8));
            if (sense.GroundKnown) orders.Target.Z = MathF.Max(orders.Target.Z, sense.GroundZ + .35f);
            orders.Speed = Land;
            orders.FlightIssue = true;
            return;
        }
        if (s.ClimbPending)
        {
            s.ClimbPending = false;
            orders.Target = Ahead(sense.Origin, sense.Heading, 8, 12);
            AboveGround(ref orders.Target, sense);
            orders.Speed = Cruise;
            orders.FlightIssue = true;
            return;
        }
        if (s.Flight == FlightPhase.Takeoff && sense.InAir) s.Flight = FlightPhase.Flying;

        float yaw = sense.CamYaw + sense.Yaw * .65f;
        float pitch = Math.Clamp(sense.CamPitch + sense.Pitch * .45f, -1.15f, 1.15f);
        bool forward = sense.Forward > .05f;
        float ahead = forward ? 30 * sense.Forward : 3;
        if (forward && sense.Boost) ahead *= 1.25f;
        ahead = Math.Clamp(ahead, 3, 42);
        orders.Target = Ahead(sense.Origin, yaw, MathF.Cos(pitch) * ahead,
            (forward ? MathF.Sin(pitch) * ahead : 0) + sense.Pitch * 10);
        AboveGround(ref orders.Target, sense);
        orders.Speed = sense.Boost ? Boost : Cruise;
        orders.FlightIssue = true;
    }

    private static void Strike(Kind kind, in Sense sense, ref Orders orders)
    {
        orders.Damaged = true;
        orders.Damage = DamageOf(kind.Size);
    }

    private static void Lunge(Session s, in Sense sense, bool first, ref Orders orders)
    {
        float heading = HeadingTo(sense.Origin, sense.TargetPosition);
        orders.Face = orders.Velocity = true;
        orders.Heading = heading;
        float lift = first || sense.VerticalSpeed < .5f ? 3 : sense.VerticalSpeed;
        orders.Impulse = new(-MathF.Sin(heading) * s.PounceSpeed, MathF.Cos(heading) * s.PounceSpeed, lift);
    }

    private static void StartBite(Session s, in Sense sense, double now, ref Orders orders)
    {
        s.Attack = AttackPhase.Bite;
        s.Started = now;
        s.Until = now + Bite;
        s.Hit = false;
        s.Frames = 0;
        orders.Charge = orders.Face = true;
        orders.Heading = HeadingTo(sense.Origin, sense.TargetPosition);
    }

    private static void Attack(Session s, Kind kind, in Sense sense, double now, ref Orders orders)
    {
        float reach = Reach(kind.Size);
        switch (s.Attack)
        {
            case AttackPhase.Pounce:
                if (!sense.TargetValid)
                {
                    s.Attack = AttackPhase.Idle;
                    s.Frames = 0;
                    orders.AttackClear = true;
                }
                else if (s.Frames > 0)
                {
                    bool first = s.Frames == PounceFrames;
                    --s.Frames;
                    Lunge(s, sense, first, ref orders);
                }
                else if (sense.TargetDistance <= reach || now >= s.Until && sense.TargetDistance <= reach + .8f)
                {
                    StartBite(s, sense, now, ref orders);
                    if (sense.TargetDistance <= reach)
                    {
                        s.Hit = true;
                        Strike(kind, sense, ref orders);
                    }
                }
                else if (now >= s.Until)
                {
                    s.Attack = AttackPhase.Cooldown;
                    s.Until = now + AttackCooldown;
                    s.Frames = 0;
                    orders.AttackClear = true;
                }
                return;
            case AttackPhase.Bite:
                if (!s.Hit && sense.TargetValid && sense.TargetDistance <= reach)
                {
                    s.Hit = true;
                    Strike(kind, sense, ref orders);
                }
                if (now >= s.Until || !sense.TargetValid || sense.PlayerMoving && now - s.Started > .15 ||
                    sense.MovedSinceBite > 1.2f)
                {
                    s.Attack = AttackPhase.Cooldown;
                    s.Until = now + AttackCooldown;
                    orders.AttackClear = true;
                }
                return;
            case AttackPhase.Cooldown:
                if (now >= s.Until) s.Attack = AttackPhase.Idle;
                return;
        }
        if (!sense.AttackEdge || s.Flight != FlightPhase.Grounded) return;
        if (!sense.TargetValid)
        {
            orders.Snap = true;
            return;
        }
        if (sense.TargetDistance <= reach)
        {
            StartBite(s, sense, now, ref orders);
            s.Hit = true;
            Strike(kind, sense, ref orders);
            return;
        }
        s.Attack = AttackPhase.Pounce;
        s.Started = now;
        s.Until = now + Pounce;
        s.Hit = false;
        s.PounceSpeed = Math.Clamp((sense.TargetDistance - reach * .6f) / .6f, 3, 13);
        s.Frames = PounceFrames - 1;
        Lunge(s, sense, true, ref orders);
    }

    private static void Drift(Session s, Kind kind, in Sense sense, bool busy, double now, ref Orders orders)
    {
        float speed = MathF.Max(0, sense.HorizontalSpeed);
        if (sense.DriftInput || busy) s.LastInput = now;
        if (sense.DriftInput || speed < .6f)
        {
            s.DriftStage = 0;
            return;
        }
        if (busy || sense.InAir || sense.Ragdoll || sense.Jumping || now - s.LastInput <= DriftIdle || speed <= 1) return;
        if (s.DriftStage == 0)
        {
            s.DriftStage = 1;
            s.DriftStageAt = now;
            orders.Drift = DriftAction.ClearTasks;
        }
        else if (s.DriftStage == 1 && now - s.DriftStageAt > DriftIdle &&
            !(kind.Species == Species.Aquatic && sense.Swimming))
        {
            s.DriftStage = 2;
            s.DriftStageAt = now;
            orders.Drift = DriftAction.ClearImmediate;
        }
    }
}
