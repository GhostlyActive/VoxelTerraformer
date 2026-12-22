using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// Dents. A car that lands hard on something is pressed against it: whatever of the car lies
/// within reach of the knock behind the surface it met, with that surface straight ahead of
/// it, breaks off. A wall takes the whole nose off evenly, a post cuts a notch, and the ground
/// under a car that falls from a roof takes its wheels. The harder the knock, the deeper it
/// reaches; glass goes long before sheet metal, and the engine block stands when everything
/// around it is gone. The car it ran into loses as much on its side.
///
/// What breaks off is gone, and from then on the car is what is left of it, read off its
/// voxels as after a photograph's cut: lighter, perhaps a wheel short, perhaps without its engine.
/// </summary>
internal sealed partial class Cars
{
    /// <summary>
    /// Metres per second a knock has to change the car's speed by, all its points together,
    /// for bodywork to break, and for a wheel that still rolls. A car that drives into a wall
    /// is knocked by a little more than its speed. Bodywork goes from about twenty kilometres
    /// an hour; a wheel takes the landing after any jump, and goes when the car comes down from
    /// the roof of a house or runs into a wall on the open road.
    /// </summary>
    private const float BodyworkBreaksFrom = 6f;
    private const float WheelsBreakFrom = 22f;

    /// <summary>Metres the hardest knock reaches into bodywork, and into a car that lands on its wheels</summary>
    private const float DeepestDent = 0.95f;
    private const float DeepestUnderTheWheels = 0.4f;

    /// <summary>The share of a knock that has to land on the treads for it to count as a landing on the wheels</summary>
    private const float OnTheWheelsFrom = 0.7f;

    /// <summary>The struck car is bitten where the points of the other landed, and at no more than this many of them</summary>
    private const int MostBites = 12;

    /// <summary>Of the voxels a crash breaks off, every so-manyth is reported as debris</summary>
    private const int DebrisEvery = 2;

    /// <summary>How far a knock reaches into the most brittle material, relative to sheet metal</summary>
    private const float MostBrittle = 1.7f;

    /// <summary>Voxels a car can be through the surface it met by the time the knock is dealt with</summary>
    private const float ThroughThePlane = 2f;

    private readonly List<Blow> _blows = new();
    private readonly List<Car> _struck = new();

    /// <summary>A voxel broke off a car in a crash: where it was, the way out of what was hit, and what it was made of</summary>
    public event Action<Vector3, Vector3, byte>? BrokeOff;

    /// <summary>
    /// Metres a knock reaches into sheet metal, by the change of speed it caused and by what
    /// took it: the treads, when the car came down on its wheels, or anything else of it.
    /// 0 for a knock the car shrugs off.
    /// </summary>
    internal static float DentOf(float knock, Touch touch)
    {
        if (touch == Touch.Tread) return knock < WheelsBreakFrom ? 0f : MathF.Min(DeepestUnderTheWheels, 0.02f * knock);

        return knock < BodyworkBreaksFrom ? 0f : MathF.Min(DeepestDent, 0.03f * (knock - 3f));
    }

    /// <summary>
    /// The car took <paramref name="impact"/>, whose points are in <see cref="_blows"/>: it
    /// loses what the knock reaches, and a car it was against loses as much on its side. False
    /// when nothing is left of the car and it is gone.
    /// </summary>
    private bool Dent(Car car, in Impact impact)
    {
        if (_blows.Count == 0) return true;

        // How hard the car was hit is what all the points took together. How that is shared
        // out among them says nothing: whichever point the solver comes to first takes the most.
        float onTheTreads = 0f;
        foreach (Blow blow in _blows)
            if (blow.Touch == Touch.Tread)
                onTheTreads += blow.Knock;

        bool onItsWheels = onTheTreads > OnTheWheelsFrom * impact.Blow;
        float depth = DentOf(impact.Blow, onItsWheels ? Touch.Tread : Touch.Hull);
        if (depth <= 0f) return true;

        // The other car first, while this one's nose is still what it ran into
        BiteStruck(car, depth, impact.Blow >= WheelsBreakFrom);
        int broken = Crush(car, impact, depth, onItsWheels);

        foreach (Car other in _struck) WhatIsLeftOf(other);

        return broken == 0 || WhatIsLeftOf(car);
    }

    /// <summary>
    /// Presses a car against what it hit. The surface it met is a plane through where the
    /// knock landed; everything of the car within reach behind that plane goes, further in
    /// where it is brittle and less far where it is tough, if what was hit lies straight ahead
    /// of it. A car that came down on its wheels loses wheels and nothing else: nothing else
    /// of it touched the ground. Wheels that still roll take any knock short of
    /// <see cref="WheelsBreakFrom"/>. Returns how many voxels went.
    /// </summary>
    private int Crush(Car car, in Impact impact, float depth, bool wheelsOnly)
    {
        VoxelBody body = car.Body;
        IReadOnlyList<Wheel> wheels = AnatomyOf(car).Wheels;
        bool wheelsToo = impact.Blow >= WheelsBreakFrom;

        // In the car's own grid: the plane it met, and the way in from there
        Vector3 met = body.ToLocal(impact.At);
        Vector3 inward = body.DirectionToLocal(impact.Push);
        float reach = depth / body.VoxelScale;
        float furthest = reach * MostBrittle * 1.25f;

        _space.Focus(impact.At, body.BoundingRadius + 1f, body);

        int size = body.Size;
        int broken = 0;

        for (int y = 0; y < size; y++)
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            // Behind the plane within reach, or a little way through it, where the car went into what it hit.
            // Not everything on the far side: the plane leans with the knock, and half the car can lie beyond it.
            var voxel = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            float behind = Vector3.Dot(voxel - met, inward);
            if (behind > furthest || behind < -ThroughThePlane) continue;

            int block = body.Get(x, y, z);
            if (block == BlockRegistry.Air) continue;

            bool wheel = _materials.IsWheel(block);
            if (wheelsOnly && !wheel) continue;
            if (wheel && !wheelsToo && Rolls(voxel, wheels)) continue;

            // Torn, not sawn off: the edge of what is left is ragged
            if (behind > reach * _materials.Brittleness(block) * Ragged(x, y, z)) continue;

            // Only with what was hit straight ahead of it: a post takes a notch out of the nose, not the nose
            Vector3 onThePlane = body.ToWorld(voxel - inward * behind);
            if (!_space.IsSolid(onThePlane - impact.Push * 0.12f, out _) && !_space.IsSolid(onThePlane - impact.Push * 0.4f, out _)) continue;

            body.Set(x, y, z, BlockRegistry.Air);
            if (++broken % DebrisEvery == 0) BrokeOff?.Invoke(body.ToWorld(voxel), impact.Push, (byte)block);
        }

        return broken;
    }

    /// <summary>Is a voxel of tyre or rim part of a wheel that still rolls?</summary>
    private static bool Rolls(Vector3 voxel, IReadOnlyList<Wheel> wheels)
    {
        const float around = CarModel.WheelDiameter * 0.5f + 1f;

        foreach (Wheel wheel in wheels)
            if (wheel.Whole && Vector3.DistanceSquared(voxel, wheel.Centre) <= around * around)
                return true;

        return false;
    }

    /// <summary>From three quarters to five quarters, the same for a voxel every time</summary>
    private static float Ragged(int x, int y, int z)
    {
        uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791);
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;

        return 0.75f + (hash & 0xffff) / 65535f * 0.5f;
    }

    /// <summary>
    /// The cars this one landed on lose what the knock reaches around the points it landed
    /// with, their rolling wheels only if the knock was one that breaks wheels; they are put
    /// in <see cref="_struck"/>
    /// </summary>
    private void BiteStruck(Car car, float depth, bool wheelsToo)
    {
        _struck.Clear();
        _blows.Sort(static (a, b) => b.Knock.CompareTo(a.Knock));

        int bites = 0;

        foreach (Blow blow in _blows)
        {
            if (blow.Against == null || !_byBody.TryGetValue(blow.Against, out Car? other) || other == car) continue;
            if (++bites > MostBites) break;

            // The way out of what was hit is the way out of the other car: the bite sits just under its skin
            Vector3 underTheSkin = blow.At - blow.Normal * (depth * 0.4f);
            IReadOnlyList<Wheel>? spared = wheelsToo ? null : AnatomyOf(other).Wheels;

            if (Bite(other.Body, underTheSkin, depth, blow.Normal, spared) > 0 && !_struck.Contains(other)) _struck.Add(other);
        }
    }

    /// <summary>
    /// Breaks off what a knock reaches of a body around a point: <paramref name="radius"/>
    /// metres into sheet metal, further into what is brittle and less far into what is tough,
    /// and not at all into the wheels of <paramref name="spared"/> that still roll. Returns
    /// how many voxels went.
    /// </summary>
    private int Bite(VoxelBody body, Vector3 centre, float radius, Vector3 outOfIt, IReadOnlyList<Wheel>? spared)
    {
        Vector3 local = body.ToLocal(centre);
        float reach = radius / body.VoxelScale;
        float widest = reach * MostBrittle;

        int minX = Math.Max(0, (int)MathF.Floor(local.X - widest));
        int maxX = Math.Min(body.Size - 1, (int)MathF.Ceiling(local.X + widest));
        int minY = Math.Max(0, (int)MathF.Floor(local.Y - widest));
        int maxY = Math.Min(body.Size - 1, (int)MathF.Ceiling(local.Y + widest));
        int minZ = Math.Max(0, (int)MathF.Floor(local.Z - widest));
        int maxZ = Math.Min(body.Size - 1, (int)MathF.Ceiling(local.Z + widest));

        int broken = 0;

        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            int block = body.Get(x, y, z);
            if (block == BlockRegistry.Air) continue;

            var voxel = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            float within = reach * _materials.Brittleness(block);
            if (Vector3.DistanceSquared(voxel, local) > within * within) continue;
            if (spared != null && _materials.IsWheel(block) && Rolls(voxel, spared)) continue;

            body.Set(x, y, z, BlockRegistry.Air);
            if (++broken % DebrisEvery == 0) BrokeOff?.Invoke(body.ToWorld(voxel), outOfIt, (byte)block);
        }

        return broken;
    }

    /// <summary>
    /// A crash broke something off a car: from here on it is what its voxels say. False when
    /// they say nothing is left, and the car is gone.
    /// </summary>
    private bool WhatIsLeftOf(Car car)
    {
        if (CarAnatomy.Of(car.Body, _materials) is not { } left)
        {
            Remove(car);
            return false;
        }

        car.Anatomy = left;
        car.Physics?.Recut(car.Body, left);
        return true;
    }
}
