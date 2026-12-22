using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// A car in the city, or what a photograph left of one. It is in one of two states: in traffic,
/// where it follows a <see cref="Route"/> along the lanes, or on its own, where
/// <see cref="CarPhysics"/> moves it by what its voxels are.
/// </summary>
internal sealed class Car
{
    public required VoxelBody Body { get; init; }
    public required CarKind Kind { get; init; }

    /// <summary>
    /// No photograph ever cut anything off it: only such a car goes back into traffic. A crash
    /// may have dented it all the same.
    /// </summary>
    public bool Whole { get; set; }

    /// <summary>What it physically is; null while it is as it was built, when its kind says it all</summary>
    public CarAnatomy? Anatomy { get; set; }

    public Route? Route { get; set; }
    public CarPhysics? Physics { get; set; }

    /// <summary>Seconds the engine has been pulling without the car getting anywhere</summary>
    public float Stuck { get; set; }

    /// <summary>The driver gave up on a car that is stuck: engine off, brake on, until something around it changes or they try again</summary>
    public bool GaveUp { get; set; }

    /// <summary>Seconds since the driver gave up</summary>
    public float GivenUpFor { get; set; }

    /// <summary>Put down with a photograph. Such a car is the player's and stays, whatever becomes of it.</summary>
    public bool Placed { get; init; }

    /// <summary>
    /// The player has driven it, and it is theirs from then on: no driver of the city's gets
    /// into it again, it stands where they leave it with the handbrake on, and nobody tows it away
    /// </summary>
    public bool Taken { get; set; }

    /// <summary>Seconds it has not moved from the spot, in traffic or out of it</summary>
    public float Stood { get; set; }

    /// <summary>
    /// Seconds the driver still backs out of where the car is stuck nose first, and the way the
    /// wheels are turned for it: away from the side the car is to point to afterwards
    /// </summary>
    public float Backing { get; set; }
    public float BackingSteer { get; set; }

    /// <summary>Where the car last had to back out, and how often it has had to there: a few times, then the driver gives up</summary>
    public Vector3 BackedOutAt { get; set; }
    public int BackedOut { get; set; }

    /// <summary>On a street behind something that is in the way: standing on the brake until the way is free</summary>
    public bool Holding { get; set; }

    public float HalfLength => CarModel.HalfLength(Kind);

    public Vector3 Velocity => Route?.Velocity ?? Physics?.Velocity ?? Vector3.Zero;
}

/// <summary>
/// Where a car in traffic is and where it is going: along the lane it is on, then through the
/// bend at the lane's end into the next lane, which is chosen as soon as the car enters this one.
/// </summary>
internal sealed class Route
{
    public Leg Leg { get; set; }
    public Leg Next { get; set; }
    public Course Lane { get; set; } = null!;
    public Course Bend { get; set; } = null!;

    /// <summary>In the bend at the end of <see cref="Leg"/> rather than on it</summary>
    public bool Bending { get; set; }

    /// <summary>Metres along the lane, or along the bend</summary>
    public float Along { get; set; }

    public float Speed { get; set; }

    /// <summary>Free metres ahead of the front bumper, as last looked</summary>
    public float Gap { get; set; } = float.MaxValue;

    /// <summary>The crossing at the end of the lane has let the car in</summary>
    public bool MayCross { get; set; }

    /// <summary>Seconds spent standing at the line with leave to cross but no room behind the crossing</summary>
    public float Held { get; set; }

    /// <summary>The crossing just passed, kept until the car's tail is out of it</summary>
    public Crossing? Leaving { get; set; }

    /// <summary>What the car last saw in its way</summary>
    public InTheWay Ahead { get; set; }

    /// <summary>
    /// Metres the car is to the right of its lane: after coming back into traffic from beside
    /// it, or on its way round something
    /// </summary>
    public float Aside { get; set; }

    /// <summary>Radians a car that came back into traffic still points to the right of its lane, fading out</summary>
    public float Askew { get; set; }

    /// <summary>Radians the car points off its lane because it is moving aside, to the right</summary>
    public float Lean { get; set; }

    /// <summary>
    /// Going round something: how many metres to the right of its lane the car drives until it
    /// is <see cref="SwerveUntil"/> along the lane, and how many metres aside it moves per
    /// metre driven to get there. 0 while it keeps to its lane.
    /// </summary>
    public float Swerve { get; set; }
    public float SwerveUntil { get; set; }
    public float SwerveSlope { get; set; }

    /// <summary>
    /// The lane the car is moving over into for good, on a street with two lanes each way; null
    /// when it goes round something to come back into its own.
    /// </summary>
    public int? ChangingTo { get; set; }

    /// <summary>Where the car will be, in metres to the right of its lane, that many metres further on</summary>
    public float AsideAhead(float ahead)
    {
        const float back = 0.45f;

        float left = Swerve != 0f && !Bending ? MathF.Max(0f, SwerveUntil - Along) : 0f;
        float out_ = MathF.Min(ahead, left);

        float aside = Towards(Aside, Swerve, SwerveSlope * out_);
        return Towards(left > 0f ? aside : Aside, 0f, back * (ahead - out_));

        static float Towards(float value, float target, float step)
            => MathF.Abs(target - value) <= step ? target : value + MathF.Sign(target - value) * step;
    }

    public Course Course => Bending ? Bend : Lane;

    public Vector3 Velocity
    {
        get
        {
            Course.At(Along, out Vector2 direction);
            return new Vector3(direction.X, 0f, direction.Y) * Speed;
        }
    }

    /// <summary>The point of the way ahead that many metres from where the car is now, and the direction there</summary>
    public Vector2 PointAhead(float ahead, out Vector2 direction)
    {
        float at = Along + ahead;

        if (!Bending)
        {
            if (at <= Lane.Length) return Lane.At(at, out direction);
            at -= Lane.Length;
        }

        if (at <= Bend.Length) return Bend.At(at, out direction);
        at -= Bend.Length;

        direction = Roads.Along(Next.Heading);
        return Roads.Start(Next) + direction * at;
    }
}

/// <summary>
/// Who may drive into a crossing. There are no lights: a car asks as it comes up to the line and
/// is let in when nobody inside or asked before it is in its way. Cars coming the same way
/// follow each other in; cars from opposite ends pass each other unless one of them turns left;
/// everything else waits its turn, in the order of asking.
/// </summary>
internal sealed class RightOfWay
{
    private sealed class Pass
    {
        public required Car Car { get; init; }
        public required Heading From { get; init; }
        public required Heading To { get; init; }
        public required float Since { get; init; }
        public bool Granted { get; set; }
    }

    private readonly Dictionary<Crossing, List<Pass>> _passes = new();

    /// <summary>Ask to drive in, heading <paramref name="from"/> and leaving heading <paramref name="to"/>; asking again changes nothing</summary>
    public void Ask(Crossing crossing, Car car, Heading from, Heading to, float now)
    {
        if (!_passes.TryGetValue(crossing, out List<Pass>? passes)) _passes[crossing] = passes = new List<Pass>();
        foreach (Pass pass in passes)
            if (pass.Car == car)
                return;

        passes.Add(new Pass { Car = car, From = from, To = to, Since = now });
    }

    public bool MayCross(Crossing crossing, Car car)
    {
        if (!_passes.TryGetValue(crossing, out List<Pass>? passes)) return false;

        foreach (Pass pass in passes)
            if (pass.Car == car)
                return pass.Granted;

        return false;
    }

    /// <summary>The car is through, or no longer wants in</summary>
    public void Leave(Crossing crossing, Car car)
    {
        if (!_passes.TryGetValue(crossing, out List<Pass>? passes)) return;

        passes.RemoveAll(pass => pass.Car == car);
        if (passes.Count == 0) _passes.Remove(crossing);
    }

    /// <summary>The car is gone from traffic altogether</summary>
    public void Forget(Car car)
    {
        foreach (Crossing crossing in _passes.Keys.ToList())
            Leave(crossing, car);
    }

    /// <summary>Let in whoever can go now. The passes of a crossing stay in the order of asking.</summary>
    public void Decide()
    {
        foreach (List<Pass> passes in _passes.Values)
        {
            for (int i = 0; i < passes.Count; i++)
            {
                Pass pass = passes[i];
                if (pass.Granted) continue;

                bool free = true;
                for (int other = 0; other < passes.Count && free; other++)
                {
                    // In the way: everyone inside, and everyone who asked earlier and still waits
                    bool counts = passes[other].Granted || other < i;
                    if (counts && other != i && !GoTogether(pass, passes[other])) free = false;
                }

                pass.Granted = free;
            }
        }
    }

    private static bool GoTogether(Pass a, Pass b)
    {
        if (a.From == b.From) return true;
        if (a.From != Roads.Reverse(b.From)) return false;

        return !CutsAcross(a) && !CutsAcross(b);
    }

    /// <summary>Turning left or right round: through the lane of whoever comes the other way</summary>
    private static bool CutsAcross(Pass pass)
        => pass.To == Roads.LeftTurn(pass.From) || pass.To == Roads.Reverse(pass.From);
}
