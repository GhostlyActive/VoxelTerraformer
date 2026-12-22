using System.Numerics;
using System.Runtime.InteropServices;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>What a car can run into: the world and the bodies standing in it</summary>
internal interface ISolidSpace
{
    /// <summary>
    /// Is the point inside something solid? <paramref name="body"/> is the car or the piece of
    /// terrain it belongs to, or null for the world itself.
    /// </summary>
    bool IsSolid(Vector3 point, out VoxelBody? body);

    /// <summary>Is the point under water?</summary>
    bool IsWater(Vector3 point);

    /// <summary>How fast a body the car touches is moving itself</summary>
    Vector3 VelocityOf(VoxelBody body);
}

/// <summary>
/// A knock a car took: the change of speed its hardest point caused and the change of speed
/// all of them caused together, in metres per second; where on the car it landed, in the
/// world; the way it pushed the car; and the body it was against, if it was one.
/// </summary>
internal readonly record struct Impact(float Knock, float Blow, Vector3 At, Vector3 Push, VoxelBody? Against);

/// <summary>
/// One point of a car that landed hard on something: where in the world, the way out of what
/// it hit, the change of speed it caused in metres per second, what of the car it is, and the
/// body it hit, if it was one
/// </summary>
internal readonly record struct Blow(Vector3 At, Vector3 Normal, float Knock, Touch Touch, VoxelBody? Against);

/// <summary>
/// A car as a rigid body: it falls, lands, tips over, slides and rolls by what its voxels are.
/// Every touching point of its <see cref="CarAnatomy"/> that ends up inside something solid is
/// pushed back out along the surface there and rubs on it: bodywork slides, the rest of a cut
/// tyre drags, and the running surface of a whole wheel rolls freely along the car while it
/// grips across it. The engine acts through those rolling points alone, so a car on its roof
/// spins nothing, and half a car pulls with the wheels it has left.
///
/// The wheels are sprung. A whole wheel feels for the ground under its hub and carries the car
/// on a spring and a damper; without them every seam between a piece of street put down and
/// the street next to it, a finger's width of gap or a step of two centimetres, would hit the
/// car like a kerb and throw it over.
///
/// The solver is the usual one for a single body among fixed things: a few rounds of impulses
/// over all contacts, with the push out of the ground kept apart from the real velocity so
/// that it never turns into a bounce.
/// </summary>
internal sealed class CarPhysics
{
    /// <summary>Seconds of one step. At the fastest fall a car moves a quarter of a metre in it, a quarter of a block.</summary>
    private const float StepSeconds = 1f / 240f;

    /// <summary>A long frame is simulated in slow motion rather than in ever more steps</summary>
    private const int MaxStepsPerFrame = 8;

    private const int Rounds = 8;

    /// <summary>Metres a touching point may stay inside a surface: without it a resting car would be pushed out and fall back in for ever</summary>
    private const float Slop = 0.01f;

    /// <summary>Share of the remaining depth pushed out per step, and the fastest that may go</summary>
    private const float PushShare = 0.2f;
    private const float MaxPush = 3f;

    private const float Bounciness = 0.15f;
    private const float BounceFrom = 2f;

    private const float HullFriction = 0.5f;
    private const float RubberFriction = 0.9f;
    private const float TreadGrip = 0.9f;

    /// <summary>What a rolling wheel loses to the road, as a share of the weight on it</summary>
    private const float RollingResistance = 0.015f;

    /// <summary>Newtons the engine can put on the road through all wheels together</summary>
    private const float EngineForce = 5200f;

    /// <summary>
    /// The share of that with which the engine holds a car back that is faster than it is meant
    /// to be. Braking is the brake's job: an engine that held back as hard as it pulls stood
    /// half a car, on its one axle, on its nose.
    /// </summary>
    private const float EngineBraking = 0.35f;

    /// <summary>Metres a wheel can be pushed up into the car beyond where it rides: after that the car sits on its bump stops</summary>
    public const float SpringTravel = 0.09f;

    /// <summary>Metres the springs give under a whole car standing still; with the stiffness tied to gravity, at any gravity</summary>
    private const float SpringSag = 0.05f;

    /// <summary>Kilograms of the car the springs are made for: a whole one. Half a car rides a little high on them.</summary>
    private const float SprungMass = 1250f;

    /// <summary>How quickly the springs stop swinging, as a share of what stops them without swinging at all</summary>
    private const float SpringDamping = 0.7f;

    /// <summary>
    /// A wheel stands on a patch, not on a point: the ground is felt at four spots this far from
    /// under the hub, and the highest counts. A gap narrower than a tyre does not swallow the wheel.
    /// </summary>
    private const float TyrePatch = 0.1f;

    private const float WheelRadius = CarModel.WheelDiameter * 0.5f * CarModel.VoxelSize;

    private const float MaxSpeed = 60f;
    private const float MaxSpin = 20f;

    /// <summary>Below these a car counts as standing still, and after this long of it, it falls asleep</summary>
    private const float StillSpeed = 0.12f;
    private const float StillSpin = 0.12f;
    private const float SleepAfter = 0.6f;

    // The directions the surface is felt out in around a point: to the faces, edges and corners of a cube
    private static readonly Vector3[] Feelers = BuildFeelers();

    private static readonly float[] FeelerReach = { 0.05f, 0.16f, 0.5f };

    /// <summary>Metres a touching point may have moved and still be on the surface it felt out last time</summary>
    private const float SameSpot = 0.03f;

    private readonly List<Contact> _contacts = new();

    // What each touching point last felt of the surface it is in. Feeling a surface out takes
    // dozens of questions; a point that has hardly moved is still on the same one, and one
    // that has moved on usually finds the next lying the same way.
    private Felt[] _felt;
    private readonly HashSet<VoxelBody> _touched = new();
    private float _pending;
    private float _still;

    public CarAnatomy Anatomy { get; private set; }

    /// <summary>Centre of mass in the world</summary>
    public Vector3 Position { get; private set; }

    public Quaternion Orientation { get; private set; }
    public Vector3 Velocity { get; set; }

    /// <summary>Turning, as an axis in the world times radians per second</summary>
    public Vector3 Spin { get; set; }

    /// <summary>At rest: nothing is simulated until <see cref="Wake"/></summary>
    public bool Asleep { get; private set; }

    /// <summary>The engine runs and pulls towards <see cref="TargetSpeed"/></summary>
    public bool Powered { get; set; }

    /// <summary>How hard the brake is on, from 0 to 1, where the wheels are locked</summary>
    public float Brake { get; set; }

    /// <summary>Metres per second the engine aims for, along the car; negative in reverse</summary>
    public float TargetSpeed { get; set; }

    /// <summary>Radians the front wheels are turned; positive is to the right</summary>
    public float Steer { get; set; }

    /// <summary>Points of rolling tread that stood on something in the last step: on level ground, one per wheel</summary>
    public int WheelsDown { get; private set; }

    /// <summary>Did anything of the car touch anything in the last step?</summary>
    public bool Touching { get; private set; }

    /// <summary>Under water in the last step: the engine is dead and the car sinks</summary>
    public bool Submerged { get; private set; }

    /// <summary>The hardest knock since the last call of <see cref="TakeImpact"/>, and the points it landed on</summary>
    private Impact _impact;
    private readonly List<Blow> _blows = new();

    /// <summary>Other bodies the car pushed against since the last <see cref="Advance"/></summary>
    public IReadOnlyCollection<VoxelBody> Touched => _touched;

    /// <summary>The car's forward direction in the world</summary>
    public Vector3 Forward => Vector3.Transform(Vector3.UnitX, Orientation);

    public Vector3 Up => Vector3.Transform(Vector3.UnitY, Orientation);

    public CarPhysics(VoxelBody body, CarAnatomy anatomy, Vector3 velocity)
    {
        Anatomy = anatomy;
        _felt = new Felt[anatomy.Shell.Length];
        Orientation = body.Rotation;
        Position = body.ToWorld(anatomy.CentreOfMass);
        Velocity = velocity;
    }

    /// <summary>
    /// The body was cut: it is lighter now and balanced differently, but it stands where it
    /// stood and moves as it moved.
    /// </summary>
    public void Recut(VoxelBody body, CarAnatomy anatomy)
    {
        Anatomy = anatomy;
        _felt = new Felt[anatomy.Shell.Length];
        Position = body.ToWorld(anatomy.CentreOfMass);
        Wake();
    }

    public void Wake()
    {
        Asleep = false;
        _still = 0f;
    }

    /// <summary>
    /// The hardest knock since this was last asked; none is a knock of nothing. With
    /// <paramref name="blows"/>, the points of the car it landed on are put there, one by one.
    /// </summary>
    public Impact TakeImpact(List<Blow>? blows = null)
    {
        Impact impact = _impact;
        _impact = default;

        if (blows != null)
        {
            blows.Clear();
            blows.AddRange(_blows);
        }

        _blows.Clear();
        return impact;
    }

    /// <summary>Puts the body where the physics has the car</summary>
    public void Pose(VoxelBody body)
    {
        Vector3 fromCentre = (Anatomy.CentreOfMass - new Vector3(body.Size * 0.5f)) * body.VoxelScale;

        body.Spin = 0f;
        body.Orientation = Orientation;
        body.Position = Position - Vector3.Transform(fromCentre, Orientation);
    }

    /// <summary>Simulates <paramref name="dt"/> seconds in fixed steps</summary>
    public void Advance(ISolidSpace space, float dt, float gravity)
    {
        _touched.Clear();
        if (Asleep) return;

        _pending = MathF.Min(_pending + dt, MaxStepsPerFrame * StepSeconds);

        while (_pending >= StepSeconds)
        {
            _pending -= StepSeconds;
            Step(space, StepSeconds, gravity);

            if (!float.IsFinite(Position.LengthSquared() + Velocity.LengthSquared() + Spin.LengthSquared()))
            {
                // Nothing a player should ever see; a car that stops dead is better than one that is gone
                Velocity = Vector3.Zero;
                Spin = Vector3.Zero;
                Asleep = true;
                return;
            }

            bool still = Velocity.LengthSquared() < StillSpeed * StillSpeed && Spin.LengthSquared() < StillSpin * StillSpin;
            _still = still && Touching ? _still + StepSeconds : 0f;

            if (_still < SleepAfter) continue;

            Velocity = Vector3.Zero;
            Spin = Vector3.Zero;
            Asleep = true;
            return;
        }
    }

    private void Step(ISolidSpace space, float dt, float gravity)
    {
        Submerged = space.IsWater(Position);

        // Water carries most of the weight and stops everything in it quickly
        Velocity -= Vector3.UnitY * (gravity * (Submerged ? 0.25f : 1f) * dt);
        float drag = Submerged ? 2.5f : 0.02f;
        Velocity *= 1f / (1f + drag * dt);
        Spin *= 1f / (1f + (Submerged ? 2.5f : 0.4f) * dt);

        Collect(space);
        Spring(space, dt, gravity);
        Solve(dt, out Vector3 push, out Vector3 pushSpin);

        if (Velocity.LengthSquared() > MaxSpeed * MaxSpeed) Velocity = Vector3.Normalize(Velocity) * MaxSpeed;
        if (Spin.LengthSquared() > MaxSpin * MaxSpin) Spin = Vector3.Normalize(Spin) * MaxSpin;

        Position += (Velocity + push) * dt;

        Vector3 turn = Spin + pushSpin;
        float angle = turn.Length() * dt;
        if (angle > 1e-9f)
            Orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(turn), angle) * Orientation);
    }

    /// <summary>One contact for every touching point that is inside something</summary>
    private void Collect(ISolidSpace space)
    {
        _contacts.Clear();
        WheelsDown = 0;

        ShellPoint[] shell = Anatomy.Shell;

        for (int i = 0; i < shell.Length; i++)
        {
            ShellPoint point = shell[i];
            ref Felt felt = ref _felt[i];

            Vector3 arm = Vector3.Transform(point.Offset, Orientation);
            Vector3 at = Position + arm;

            if (!space.IsSolid(at, out VoxelBody? other))
            {
                felt.Known = false;
                continue;
            }

            Vector3 normal;
            bool sameSpot = felt.Known && Vector3.DistanceSquared(at, felt.At) < SameSpot * SameSpot;

            if (sameSpot && SurfaceAt(space, at, felt.Normal, out float depth) && depth >= 0f)
            {
                normal = felt.Normal;
            }
            else
            {
                FeelSurface(space, at, felt.Known ? felt.Normal : Vector3.Zero, out normal, out depth);
                felt = new Felt { At = at, Normal = normal, Known = true };
            }

            Vector3 surface = other != null ? space.VelocityOf(other) : Vector3.Zero;
            float approach = Vector3.Dot(VelocityAt(arm) - surface, normal);

            _contacts.Add(new Contact
            {
                Arm = arm,
                Normal = normal,
                Touch = point.Touch,
                Front = point.Front,
                Other = other,
                SurfaceVelocity = surface,
                NormalMass = 1f / Resistance(arm, normal),
                Bounce = approach < -BounceFrom ? -Bounciness * approach : 0f,
                Push = MathF.Min(MaxPush, PushShare * MathF.Max(0f, depth - Slop) / StepSeconds),
            });

            if (point.Touch == Touch.Tread) WheelsDown++;
        }
    }

    /// <summary>
    /// The suspension: every whole wheel feels for the ground straight down from its hub, in
    /// the car's own down, and pushes the car off it with a spring and a damper. What it
    /// stands on becomes a contact too, with the spring's push as its load, so the wheel grips,
    /// rolls and drives there like any tread.
    /// </summary>
    private void Spring(ISolidSpace space, float dt, float gravity)
    {
        Vector3 up = Up;
        Vector3 forward = Forward;
        Vector3 right = Vector3.Transform(Vector3.UnitZ, Orientation);

        // The wheel rides where its tread just touches; from there the spring has its sag left to let go and its travel to take up
        const float highest = WheelRadius - SpringTravel;
        const float lowest = WheelRadius + SpringSag;

        float stiffness = SprungMass * gravity / (4f * SpringSag);
        float damping = 2f * SpringDamping * MathF.Sqrt(stiffness * SprungMass / 4f);
        float most = stiffness * (SpringSag + SpringTravel) * 1.5f;

        Span<Vector3> met = stackalloc Vector3[4];

        foreach (WheelMount wheel in Anatomy.Mounts)
        {
            Vector3 hubArm = Vector3.Transform(wheel.Hub, Orientation);
            Vector3 hub = Position + hubArm;

            float nearest = float.MaxValue;
            VoxelBody? other = null;
            int found = 0;

            for (int spot = 0; spot < 4; spot++)
            {
                Vector3 aside = spot switch
                {
                    0 => forward * TyrePatch,
                    1 => forward * -TyrePatch,
                    2 => right * TyrePatch,
                    _ => right * -TyrePatch,
                };

                // A little further than the spring reaches: under a car that leans, the far side
                // of the patch is lower than the near one, and the lie of the ground needs both
                float reached = Reach(space, hub + aside, -up, highest, lowest + TyrePatch, out VoxelBody? stoodOn);
                met[spot] = aside - up * reached;

                if (reached > lowest + TyrePatch) continue;

                found |= 1 << spot;
                if (reached < nearest)
                {
                    nearest = reached;
                    other = stoodOn;
                }
            }

            if (nearest > lowest) continue;

            // The lie of the ground under the tyre, along the car and across it, from the spots
            // that found some; where a pair is incomplete the ground is taken to lie as the car
            // does. A spring pushing along the car's own up instead would shove a leaning car
            // along the ground. Never far from the car's up: the face of a kerb is no ground.
            Vector3 along = (found & 0b0011) == 0b0011 ? met[0] - met[1] : forward;
            Vector3 across = (found & 0b1100) == 0b1100 ? met[2] - met[3] : right;

            Vector3 normal = up;
            Vector3 lie = Vector3.Cross(across, along);
            if (lie.LengthSquared() > 1e-8f)
            {
                lie = Vector3.Normalize(lie);
                if (Vector3.Dot(lie, up) > 0.85f) normal = lie;
            }

            Vector3 arm = hubArm - up * nearest;
            Vector3 surface = other != null ? space.VelocityOf(other) : Vector3.Zero;
            float closing = -Vector3.Dot(VelocityAt(arm) - surface, normal);
            float force = Math.Clamp(stiffness * (lowest - nearest) + damping * closing, 0f, most);

            if (force <= 0f) continue;

            Push(normal * (force * dt), arm);

            _contacts.Add(new Contact
            {
                Arm = arm,
                Normal = normal,
                Touch = Touch.Tread,
                Front = wheel.Front,
                Other = other,
                SurfaceVelocity = surface,
                Sprung = true,
                Pressing = force * dt,
            });

            WheelsDown++;
        }

        Touching = _contacts.Count > 0;
    }

    /// <summary>
    /// How far along <paramref name="down"/> from <paramref name="from"/> the ground begins,
    /// looked for between <paramref name="first"/> and <paramref name="last"/> metres. Ground
    /// already at the first counts as that near; none up to the last gives more than the last.
    /// </summary>
    private static float Reach(ISolidSpace space, Vector3 from, Vector3 down, float first, float last, out VoxelBody? body)
    {
        if (space.IsSolid(from + down * first, out body)) return first;

        const float stride = 0.035f;

        float free = first;
        float solid = first + stride;
        while (!space.IsSolid(from + down * solid, out body))
        {
            free = solid;
            solid += stride;
            if (free > last) return float.MaxValue;
        }

        for (int i = 0; i < 3; i++)
        {
            float middle = (free + solid) * 0.5f;
            if (space.IsSolid(from + down * middle, out VoxelBody? met)) (solid, body) = (middle, met);
            else free = middle;
        }

        return solid;
    }

    /// <summary>
    /// Which way is out, and how far? The space only answers "solid or not", so the surface is
    /// felt out. A first guess at the way out comes from the directions that are free a little
    /// way off. Then the surface is found at four spots around the point, which gives its true
    /// lie: on a piece of street put down at a slant the guess alone is off by ten degrees and
    /// more, enough to make a standing car creep and a rolling one wobble.
    /// </summary>
    private static void FeelSurface(ISolidSpace space, Vector3 point, Vector3 lastWayOut, out Vector3 normal, out float depth)
    {
        normal = Vector3.Zero;

        // The way out of the surface the point was in a moment ago is the first guess, if it leads out of this one too
        if (lastWayOut != Vector3.Zero && !space.IsSolid(point + lastWayOut * FeelerReach[1], out _)) normal = lastWayOut;

        foreach (float reach in FeelerReach)
        {
            if (normal != Vector3.Zero) break;

            Vector3 free = Vector3.Zero;
            foreach (Vector3 feeler in Feelers)
                if (!space.IsSolid(point + feeler * reach, out _))
                    free += feeler;

            if (free.LengthSquared() < 0.01f) continue;

            normal = Vector3.Normalize(free);
            break;
        }

        // Deeper in than the feelers reach: up is the best guess, and out it goes step by step
        if (normal == Vector3.Zero)
        {
            normal = Vector3.UnitY;
            depth = 0.5f;
            return;
        }

        Vector3 across = Vector3.Normalize(Vector3.Cross(normal, MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        Vector3 along = Vector3.Cross(normal, across);

        const float spread = 0.12f;

        if (SurfaceAt(space, point + across * spread, normal, out float right) &&
            SurfaceAt(space, point - across * spread, normal, out float left) &&
            SurfaceAt(space, point + along * spread, normal, out float ahead) &&
            SurfaceAt(space, point - along * spread, normal, out float behind))
        {
            Vector3 lie = Vector3.Cross(across * (2f * spread) + normal * (right - left), along * (2f * spread) + normal * (ahead - behind));
            if (Vector3.Dot(lie, normal) > 0f) normal = Vector3.Normalize(lie);
        }

        depth = SurfaceAt(space, point, normal, out float out_) ? MathF.Max(0f, out_) : 0.5f;
    }

    /// <summary>
    /// How far along <paramref name="direction"/> from <paramref name="from"/> the surface lies:
    /// positive when the point is inside and the surface ahead, negative when it is outside and
    /// the surface behind it. False when there is none within reach.
    /// </summary>
    private static bool SurfaceAt(ISolidSpace space, Vector3 from, Vector3 direction, out float distance)
    {
        const float stride = 0.04f;
        const float furthest = 0.6f;

        bool inside = space.IsSolid(from, out _);
        float sign = inside ? 1f : -1f;

        float near = 0f;
        float far = stride;
        while (space.IsSolid(from + direction * (sign * far), out _) == inside)
        {
            near = far;
            far += stride;

            if (far > furthest)
            {
                distance = 0f;
                return false;
            }
        }

        for (int i = 0; i < 4; i++)
        {
            float middle = (near + far) * 0.5f;
            if (space.IsSolid(from + direction * (sign * middle), out _) == inside) near = middle;
            else far = middle;
        }

        distance = sign * (near + far) * 0.5f;
        return true;
    }

    private void Solve(float dt, out Vector3 push, out Vector3 pushSpin)
    {
        push = Vector3.Zero;
        pushSpin = Vector3.Zero;

        Span<Contact> contacts = CollectionsMarshal.AsSpan(_contacts);
        if (contacts.Length == 0) return;

        Vector3 axle = Vector3.Transform(Vector3.UnitZ, Orientation);
        (float steerSin, float steerCos) = MathF.SinCos(Steer);

        bool engine = Powered && !Submerged && Anatomy.HasEngine;
        float enginePerPoint = engine && WheelsDown > 0 ? EngineForce * dt / WheelsDown : 0f;

        for (int round = 0; round < Rounds; round++)
        {
            for (int i = 0; i < contacts.Length; i++)
            {
                ref Contact contact = ref contacts[i];
                Vector3 normal = contact.Normal;
                Vector3 arm = contact.Arm;

                float pressing = contact.Pressing;

                // A sprung wheel presses as hard as its spring does; everything else as hard as it takes
                if (!contact.Sprung)
                {
                    // Nothing goes further in; a hard landing comes back out with a little of its speed
                    float approach = Vector3.Dot(VelocityAt(arm) - contact.SurfaceVelocity, normal);
                    pressing = MathF.Max(0f, contact.Pressing + (contact.Bounce - approach) * contact.NormalMass);
                    Push(normal * (pressing - contact.Pressing), arm);
                    contact.Pressing = pressing;

                    // What is already in is moved out, as a shift that never becomes speed
                    float creeping = Vector3.Dot(push + Vector3.Cross(pushSpin, arm), normal);
                    float lifting = MathF.Max(0f, contact.Lifting + (contact.Push - creeping) * contact.NormalMass);
                    Vector3 lift = normal * (lifting - contact.Lifting);
                    contact.Lifting = lifting;
                    push += lift / Anatomy.Mass;
                    pushSpin += Turn(Vector3.Cross(arm, lift));
                }

                Vector3 side = axle - normal * Vector3.Dot(axle, normal);

                // A wheel lying on its side has no direction to roll in: it is rubber on the ground
                if (contact.Touch != Touch.Tread || side.LengthSquared() < 0.25f)
                {
                    Rub(ref contact, contact.Touch == Touch.Hull ? HullFriction : RubberFriction);
                    continue;
                }

                side = Vector3.Normalize(side);
                Vector3 roll = Vector3.Cross(normal, side);

                if (contact.Front && Steer != 0f)
                    (roll, side) = (roll * steerCos + side * steerSin, side * steerCos - roll * steerSin);

                // Across the wheel it grips
                float sliding = Vector3.Dot(VelocityAt(arm) - contact.SurfaceVelocity, side);
                float grip = Math.Clamp(contact.Gripping - sliding / Resistance(arm, side), -TreadGrip * pressing, TreadGrip * pressing);
                Push(side * (grip - contact.Gripping), arm);
                contact.Gripping = grip;

                // Along it, it rolls: pulled by the engine, held by the brake, or left to itself
                float rolling = Vector3.Dot(VelocityAt(arm) - contact.SurfaceVelocity, roll);
                float wanted;
                float limit;

                if (Brake > 0f)
                {
                    wanted = -rolling;
                    limit = Brake * TreadGrip * pressing;
                }
                else if (engine)
                {
                    // Pulling the way it is meant to go, forwards or in reverse, or holding back a car that is too fast
                    wanted = TargetSpeed - rolling;
                    bool holdingBack = TargetSpeed >= 0f ? wanted < 0f : wanted > 0f;
                    limit = MathF.Min(TreadGrip * pressing, enginePerPoint * (holdingBack ? EngineBraking : 1f));
                }
                else
                {
                    wanted = -rolling;
                    limit = RollingResistance * pressing;
                }

                float driving = Math.Clamp(contact.Driving + wanted / Resistance(arm, roll), -limit, limit);
                Push(roll * (driving - contact.Driving), arm);
                contact.Driving = driving;
            }
        }

        // What landed hard in this step, as one knock: where its weight was, and which way it pushed
        float hardest = 0f;
        float together = 0f;
        Vector3 at = Vector3.Zero;
        Vector3 pushed = Vector3.Zero;
        VoxelBody? against = null;

        foreach (ref Contact contact in contacts)
        {
            if (contact.Other != null && contact.Pressing > 0f) _touched.Add(contact.Other);
            if (contact.Bounce <= 0f || contact.Pressing <= 0f) continue;

            float knock = contact.Pressing / Anatomy.Mass;
            if (knock > hardest)
            {
                hardest = knock;
                against = contact.Other;
            }

            together += knock;
            at += contact.Arm * knock;
            pushed += contact.Normal * knock;
        }

        if (hardest <= _impact.Knock) return;

        _impact = new Impact(hardest, together, Position + at / together, pushed.LengthSquared() > 1e-12f ? Vector3.Normalize(pushed) : Vector3.UnitY, against);

        _blows.Clear();
        foreach (ref Contact contact in contacts)
            if (contact.Bounce > 0f && contact.Pressing > 0f)
                _blows.Add(new Blow(Position + contact.Arm, contact.Normal, contact.Pressing / Anatomy.Mass, contact.Touch, contact.Other));
    }

    /// <summary>Friction of a point that does not roll: against the sliding, at most a share of how hard it presses</summary>
    private void Rub(ref Contact contact, float friction)
    {
        Vector3 velocity = VelocityAt(contact.Arm) - contact.SurfaceVelocity;
        Vector3 sliding = velocity - contact.Normal * Vector3.Dot(velocity, contact.Normal);

        float speed = sliding.Length();
        if (speed < 1e-6f) return;

        Vector3 along = sliding / speed;
        Vector3 rubbing = contact.Rubbing - along * (speed / Resistance(contact.Arm, along));

        float most = friction * contact.Pressing;
        float length = rubbing.Length();
        if (length > most) rubbing *= most / length;

        Push(rubbing - contact.Rubbing, contact.Arm);
        contact.Rubbing = rubbing;
    }

    private Vector3 VelocityAt(Vector3 arm) => Velocity + Vector3.Cross(Spin, arm);

    private void Push(Vector3 impulse, Vector3 arm)
    {
        Velocity += impulse / Anatomy.Mass;
        Spin += Turn(Vector3.Cross(arm, impulse));
    }

    /// <summary>The turning a twist in the world causes: into the car's frame, through its inertia, and back</summary>
    private Vector3 Turn(Vector3 twist)
        => Vector3.Transform(Anatomy.Turn(Vector3.Transform(twist, Quaternion.Conjugate(Orientation))), Orientation);

    /// <summary>How hard the car is to move at a point in a direction: the inverse of the mass it shows there</summary>
    private float Resistance(Vector3 arm, Vector3 direction)
        => 1f / Anatomy.Mass + Vector3.Dot(direction, Vector3.Cross(Turn(Vector3.Cross(arm, direction)), arm));

    private static Vector3[] BuildFeelers()
    {
        var feelers = new List<Vector3>();

        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
            if (x != 0 || y != 0 || z != 0)
                feelers.Add(Vector3.Normalize(new Vector3(x, y, z)));

        return feelers.ToArray();
    }

    private struct Felt
    {
        public Vector3 At;
        public Vector3 Normal;
        public bool Known;
    }

    private struct Contact
    {
        /// <summary>From the centre of mass to the point, in the world</summary>
        public Vector3 Arm;

        /// <summary>Out of the surface</summary>
        public Vector3 Normal;

        public Touch Touch;
        public bool Front;
        public VoxelBody? Other;
        public Vector3 SurfaceVelocity;

        /// <summary>Impulse per metre per second at this point along the normal</summary>
        public float NormalMass;

        /// <summary>Speed the point is to leave the surface with after a hard landing</summary>
        public float Bounce;

        /// <summary>Speed the point is to be moved out of the surface with</summary>
        public float Push;

        /// <summary>A wheel on its spring: how hard it presses is given, not worked out</summary>
        public bool Sprung;

        // What has been applied so far in this step; the limits hold for the sums
        public float Pressing;
        public float Lifting;
        public float Gripping;
        public float Driving;
        public Vector3 Rubbing;
    }
}
