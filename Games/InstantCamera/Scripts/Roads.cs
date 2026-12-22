using System.Collections.Concurrent;
using System.Numerics;

namespace Games.InstantCamera;

internal enum Heading : byte
{
    North,
    East,
    South,
    West,
}

/// <summary>Where two streets of the grid meet, by the indices of their grid lines</summary>
internal readonly record struct Crossing(int X, int Z)
{
    public Vector2 Centre => new(CityGrid.LineX(X), CityGrid.LineZ(Z));

    public Crossing Towards(Heading heading) => heading switch
    {
        Heading.North => new Crossing(X, Z - 1),
        Heading.East => new Crossing(X + 1, Z),
        Heading.South => new Crossing(X, Z + 1),
        _ => new Crossing(X - 1, Z),
    };
}

/// <summary>One lane of a street from a crossing to the next one in a direction; lane 0 is the one next to the centre line</summary>
internal readonly record struct Leg(Crossing From, Heading Heading, int Lane)
{
    public Crossing To => From.Towards(Heading);
}

/// <summary>
/// The streets as traffic sees them: crossings joined by lanes, read off the same grid and the
/// same lie of the land the generator builds from, so nothing has to be stored or kept in step.
/// Traffic keeps to the right. A lane runs from where the bend out of one crossing ends to where
/// the bend into the next begins, a little before the pedestrian crossing.
///
/// Positions are (x, z) pairs; north is -Z, and to the right of north is east.
/// </summary>
internal static class Roads
{
    /// <summary>Height of the road surface</summary>
    public const float Level = CityTerrain.CityLevel;

    private const float StreetLane = 2f;
    private const float InnerLane = 1.5f;
    private const float OuterLane = 5.5f;

    /// <summary>Metres per second traffic drives on a free street, and on a boulevard</summary>
    private const float StreetSpeed = 10f;
    private const float BoulevardSpeed = 13f;

    private static readonly ConcurrentDictionary<Crossing, bool> KnownCrossings = new();
    private static readonly ConcurrentDictionary<(Crossing, Heading), bool> KnownStreets = new();

    public static Vector2 Along(Heading heading) => heading switch
    {
        Heading.North => new Vector2(0f, -1f),
        Heading.East => new Vector2(1f, 0f),
        Heading.South => new Vector2(0f, 1f),
        _ => new Vector2(-1f, 0f),
    };

    /// <summary>The direction to the right of a heading, where its lanes lie</summary>
    public static Vector2 RightOf(Heading heading) => Along(RightTurn(heading));

    public static Heading RightTurn(Heading heading) => (Heading)(((int)heading + 1) & 3);
    public static Heading LeftTurn(Heading heading) => (Heading)(((int)heading + 3) & 3);
    public static Heading Reverse(Heading heading) => (Heading)(((int)heading + 2) & 3);

    private static bool RunsNorthSouth(Heading heading) => heading is Heading.North or Heading.South;

    public static bool IsBoulevard(Crossing from, Heading heading)
        => RunsNorthSouth(heading) ? CityGrid.IsBoulevard(true, from.X) : CityGrid.IsBoulevard(false, from.Z);

    public static int LaneCount(Crossing from, Heading heading) => IsBoulevard(from, heading) ? 2 : 1;

    /// <summary>Metres from the centre line of the street to the middle of the lane</summary>
    public static float LaneOffset(Leg leg)
        => !IsBoulevard(leg.From, leg.Heading) ? StreetLane : leg.Lane == 0 ? InnerLane : OuterLane;

    public static float SpeedLimit(Leg leg) => IsBoulevard(leg.From, leg.Heading) ? BoulevardSpeed : StreetSpeed;

    /// <summary>
    /// Metres from the middle of a crossing to where its bends begin and end on the street
    /// running along <paramref name="along"/>: a little outside the other street's road. Any
    /// further out, and a car turning right would have to cut across the corner of the sidewalk
    /// to get round; the lanes of a boulevard run closer to the kerb, so its bends are tighter.
    /// </summary>
    public static float Reach(Crossing crossing, Heading along)
    {
        bool crossRunsNorthSouth = !RunsNorthSouth(along);
        int cross = crossRunsNorthSouth ? crossing.X : crossing.Z;

        return CityGrid.RoadHalf(crossRunsNorthSouth, cross) + (CityGrid.IsBoulevard(crossRunsNorthSouth, cross) ? 1.35f : 2.5f);
    }

    /// <summary>
    /// Metres before the end of a lane at which a waiting car's bumper stops: short of the other
    /// street's sidewalk, which carries on over the road as the pedestrian crossing
    /// </summary>
    public static float LineBefore(Leg leg)
    {
        bool crossRunsNorthSouth = !RunsNorthSouth(leg.Heading);
        int cross = crossRunsNorthSouth ? leg.To.X : leg.To.Z;

        return CityGrid.HalfWidth(crossRunsNorthSouth, cross) + 0.5f - Reach(leg.To, leg.Heading);
    }

    /// <summary>Is there a crossing here at all? Only where the city's flat ground reaches all around it.</summary>
    public static bool Exists(Crossing crossing) => KnownCrossings.GetOrAdd(crossing, static crossing =>
    {
        const int around = 11;
        Vector2 centre = crossing.Centre;
        return CityTerrain.IsPlainArea((int)centre.X - around, (int)centre.Y - around, (int)centre.X + around, (int)centre.Y + around);
    });

    /// <summary>Does the street from a crossing in a direction run all the way to the next crossing?</summary>
    public static bool IsOpen(Crossing from, Heading heading) => KnownStreets.GetOrAdd((from, heading), static key =>
    {
        (Crossing from, Heading heading) = key;
        Crossing to = from.Towards(heading);
        if (!Exists(from) || !Exists(to)) return false;

        Vector2 start = from.Centre;
        Vector2 step = Along(heading);
        Vector2 aside = RightOf(heading) * (CityGrid.RoadHalf(RunsNorthSouth(heading), RunsNorthSouth(heading) ? from.X : from.Z) - 1);
        float length = Vector2.Distance(start, to.Centre);

        for (float along = 0f; along <= length; along += 8f)
        {
            Vector2 middle = start + step * along;
            if (!IsPlain(middle + aside) || !IsPlain(middle - aside)) return false;
        }

        return true;
    });

    private static bool IsPlain(Vector2 at) => CityTerrain.IsPlain((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));

    /// <summary>Where a lane begins: where the bend out of its first crossing ends</summary>
    public static Vector2 Start(Leg leg)
        => leg.From.Centre + Along(leg.Heading) * Reach(leg.From, leg.Heading) + RightOf(leg.Heading) * LaneOffset(leg);

    /// <summary>Where a lane ends: where the bend into its second crossing begins</summary>
    public static Vector2 End(Leg leg)
        => leg.To.Centre - Along(leg.Heading) * Reach(leg.To, leg.Heading) + RightOf(leg.Heading) * LaneOffset(leg);

    /// <summary>
    /// The lane a car at <paramref name="position"/> facing <paramref name="facing"/> would
    /// drive in: the nearest lane of the street it is on that runs roughly its way.
    /// <paramref name="along"/> is how far down the lane it is, <paramref name="aside"/> how many
    /// metres to the right of the lane's middle, <paramref name="askew"/> by how many radians it
    /// points to the right of the lane. False off the streets, in a crossing, on a street that
    /// leads nowhere, and for a car standing across the street.
    /// </summary>
    public static bool TryFind(Vector2 position, Vector2 facing, out Leg leg, out float along, out float aside, out float askew)
    {
        leg = default;
        along = aside = askew = 0f;

        if (facing.LengthSquared() < 1e-6f) return false;
        facing = Vector2.Normalize(facing);

        return TryFindOn(true, position, facing, ref leg, ref along, ref aside, ref askew) ||
               TryFindOn(false, position, facing, ref leg, ref along, ref aside, ref askew);
    }

    private static bool TryFindOn(bool northSouth, Vector2 position, Vector2 facing, ref Leg leg, ref float along, ref float aside, ref float askew)
    {
        // The nearest street running this way, and the two crossings on it the position lies between
        int street = northSouth
            ? (int)MathF.Round((position.X - CityGrid.LineX(0)) / CityGrid.PitchX)
            : (int)MathF.Round((position.Y - CityGrid.LineZ(0)) / CityGrid.PitchZ);
        float line = northSouth ? CityGrid.LineX(street) : CityGrid.LineZ(street);
        float across = (northSouth ? position.X : position.Y) - line;

        if (MathF.Abs(across) >= CityGrid.RoadHalf(northSouth, street)) return false;

        int before = northSouth
            ? (int)MathF.Floor((position.Y - CityGrid.LineZ(0)) / CityGrid.PitchZ)
            : (int)MathF.Floor((position.X - CityGrid.LineX(0)) / CityGrid.PitchX);

        // Low coordinates first: for a street running north to south that is its northern crossing
        Crossing low = northSouth ? new Crossing(street, before) : new Crossing(before, street);
        Heading ahead = northSouth ? Heading.South : Heading.East;

        Heading heading = Vector2.Dot(facing, Along(ahead)) >= 0f ? ahead : Reverse(ahead);
        Vector2 direction = Along(heading);
        if (Vector2.Dot(facing, direction) < 0.3f) return false;

        Crossing from = heading == ahead ? low : low.Towards(ahead);
        if (!IsOpen(from, heading)) return false;

        Vector2 right = RightOf(heading);
        float offset = Vector2.Dot(position - from.Centre, right);

        int lane = 0;
        if (LaneCount(from, heading) == 2 && offset > (InnerLane + OuterLane) * 0.5f) lane = 1;

        var found = new Leg(from, heading, lane);
        Vector2 start = Start(found);
        float travelled = Vector2.Dot(position - start, direction);
        if (travelled < 0f || travelled > Vector2.Distance(start, End(found))) return false;

        leg = found;
        along = travelled;
        aside = offset - LaneOffset(found);
        askew = MathF.Atan2(Vector2.Dot(facing, right), Vector2.Dot(facing, direction));
        return true;
    }
}

/// <summary>
/// A line to drive along: straight down a lane, or the bend from one lane into another. Where
/// one is at a distance along it, and which way it points there.
/// </summary>
internal sealed class Course
{
    private readonly Vector2[] _points;
    private readonly float[] _reached;

    public float Length { get; }

    private Course(Vector2[] points)
    {
        _points = points;
        _reached = new float[points.Length];

        for (int i = 1; i < points.Length; i++)
            _reached[i] = _reached[i - 1] + Vector2.Distance(points[i - 1], points[i]);

        Length = _reached[^1];
    }

    public static Course Line(Vector2 from, Vector2 to) => new(new[] { from, to });

    /// <summary>
    /// A bend that leaves <paramref name="from"/> in one direction and arrives at
    /// <paramref name="to"/> in another: close to a quarter of an ellipse for a turn, half a
    /// circle for turning round, and a straight line for going straight on.
    /// </summary>
    public static Course Bend(Vector2 from, Vector2 leaving, Vector2 to, Vector2 arriving)
    {
        float turning = Vector2.Dot(leaving, arriving);
        if (turning > 0.99f) return Line(from, to);

        const float quarter = 0.5523f;
        Vector2 across = to - from;

        float leave = turning < -0.99f ? across.Length() * 2f / 3f : quarter * MathF.Abs(Vector2.Dot(across, leaving));
        float arrive = turning < -0.99f ? leave : quarter * MathF.Abs(Vector2.Dot(across, arriving));

        Vector2 first = from + leaving * leave;
        Vector2 second = to - arriving * arrive;

        const int pieces = 14;
        var points = new Vector2[pieces + 1];

        for (int i = 0; i <= pieces; i++)
        {
            float t = i / (float)pieces;
            float u = 1f - t;
            points[i] = from * (u * u * u) + first * (3f * u * u * t) + second * (3f * u * t * t) + to * (t * t * t);
        }

        return new Course(points);
    }

    public Vector2 At(float along, out Vector2 direction)
    {
        along = Math.Clamp(along, 0f, Length);

        int piece = 1;
        while (piece < _points.Length - 1 && _reached[piece] < along) piece++;

        Vector2 from = _points[piece - 1];
        Vector2 to = _points[piece];
        float span = _reached[piece] - _reached[piece - 1];

        direction = span > 1e-6f ? (to - from) / span : Vector2.UnitX;
        return span > 1e-6f ? from + direction * (along - _reached[piece - 1]) : from;
    }
}
