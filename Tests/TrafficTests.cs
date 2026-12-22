using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.MathTools;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// The streets as traffic reads them off the city's grid: which side to drive on, where a lane
/// ends and its bends begin, and which lane a car that comes from somewhere else is in.
/// </summary>
public class RoadsTests
{
    // The generator registers the city's materials; the roads themselves are formulas
    private static readonly CityGenerator City = new();

    /// <summary>A crossing downtown from which streets lead off in all four directions</summary>
    private static Crossing FourWays()
    {
        for (int z = -3; z <= 3; z++)
        for (int x = -3; x <= 3; x++)
        {
            var crossing = new Crossing(x, z);
            if (Enum.GetValues<Heading>().All(heading => Roads.IsOpen(crossing, heading))) return crossing;
        }

        throw new InvalidOperationException("No crossing with four streets downtown");
    }

    private static bool OnTheRoad(Vector2 at)
        => CityGrid.PavementAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y)) is not (Pavement.None or Pavement.Sidewalk);

    [Fact]
    public void TrafficKeepsToTheRight()
    {
        Crossing crossing = FourWays();

        // Heading north the right-hand side is the east, heading east it is the south
        Assert.True(Roads.Start(new Leg(crossing, Heading.North, 0)).X > crossing.Centre.X);
        Assert.True(Roads.Start(new Leg(crossing, Heading.South, 0)).X < crossing.Centre.X);
        Assert.True(Roads.Start(new Leg(crossing, Heading.East, 0)).Y > crossing.Centre.Y);
        Assert.True(Roads.Start(new Leg(crossing, Heading.West, 0)).Y < crossing.Centre.Y);
    }

    [Fact]
    public void ALaneRunsStraightDownItsStreetOnTheRoad()
    {
        Crossing crossing = FourWays();

        foreach (Heading heading in Enum.GetValues<Heading>())
        for (int lane = 0; lane < Roads.LaneCount(crossing, heading); lane++)
        {
            var leg = new Leg(crossing, heading, lane);
            Vector2 start = Roads.Start(leg);
            Vector2 end = Roads.End(leg);

            Assert.True(Vector2.Dot(Vector2.Normalize(end - start), Roads.Along(heading)) > 0.9999f);

            Course course = Course.Line(start, end);
            for (float along = 0f; along <= course.Length; along += 1f)
            {
                Vector2 at = course.At(along, out Vector2 direction);
                var right = new Vector2(-direction.Y, direction.X);

                Assert.True(OnTheRoad(at + right * 0.9f) && OnTheRoad(at - right * 0.9f), $"{leg} leaves the road at {at}");
            }
        }
    }

    /// <summary>
    /// Every way through every crossing downtown: the bend joins the two lanes, leaves and
    /// arrives along them, and keeps the whole width of a car on the road. The kerb at the
    /// corner is what a turn to the right comes closest to.
    /// </summary>
    [Fact]
    public void EveryBendJoinsItsLanesAndKeepsACarOnTheRoad()
    {
        int bends = 0;

        for (int z = -3; z <= 3; z++)
        for (int x = -3; x <= 3; x++)
        {
            var crossing = new Crossing(x, z);

            foreach (Heading heading in Enum.GetValues<Heading>())
            {
                Crossing from = crossing.Towards(Roads.Reverse(heading));
                if (!Roads.IsOpen(from, heading)) continue;

                foreach (Heading onward in Enum.GetValues<Heading>())
                {
                    if (!Roads.IsOpen(crossing, onward)) continue;

                    for (int lane = 0; lane < Roads.LaneCount(from, heading); lane++)
                    for (int next = 0; next < Roads.LaneCount(crossing, onward); next++)
                    {
                        // Straight on, a car stays in its lane; only a turn may end in either
                        if (onward == heading && next != lane) continue;

                        var leg = new Leg(from, heading, lane);
                        var after = new Leg(crossing, onward, next);
                        Course bend = Course.Bend(Roads.End(leg), Roads.Along(heading), Roads.Start(after), Roads.Along(onward));
                        bends++;

                        Assert.True(Vector2.Distance(bend.At(0f, out Vector2 leaving), Roads.End(leg)) < 1e-3f, $"{leg} into {after} does not begin at the lane's end");
                        Assert.True(Vector2.Distance(bend.At(bend.Length, out Vector2 arriving), Roads.Start(after)) < 1e-3f, $"{leg} into {after} does not end at the lane's start");
                        Assert.True(Vector2.Dot(leaving, Roads.Along(heading)) > 0.97f, $"{leg} into {after} leaves at an angle");
                        Assert.True(Vector2.Dot(arriving, Roads.Along(onward)) > 0.97f, $"{leg} into {after} arrives at an angle");

                        for (float along = 0f; along <= bend.Length; along += 0.2f)
                        {
                            Vector2 at = bend.At(along, out Vector2 direction);
                            var right = new Vector2(-direction.Y, direction.X);

                            Assert.True(OnTheRoad(at + right * 0.9f) && OnTheRoad(at - right * 0.9f),
                                $"{leg} into {after} leaves the road at {at}");
                        }
                    }
                }
            }
        }

        Assert.True(bends > 200, $"only {bends} bends were looked at");
    }

    [Fact]
    public void TurningRoundIsHalfACircleIntoTheOtherLane()
    {
        var from = new Vector2(2f, 10f);
        var to = new Vector2(-2f, 10f);
        Course bend = Course.Bend(from, new Vector2(0f, -1f), to, new Vector2(0f, 1f));

        Assert.InRange(bend.Length, MathF.PI * 2f * 0.97f, MathF.PI * 2f * 1.03f);

        Vector2 middle = bend.At(bend.Length * 0.5f, out Vector2 across);
        Assert.InRange(middle.Y, 7.9f, 8.1f);
        Assert.True(Vector2.Dot(across, new Vector2(-1f, 0f)) > 0.99f);
    }

    [Fact]
    public void ACarIsFoundInTheLaneItDrivesIn()
    {
        Crossing crossing = FourWays();

        foreach (Heading heading in Enum.GetValues<Heading>())
        for (int lane = 0; lane < Roads.LaneCount(crossing, heading); lane++)
        {
            var leg = new Leg(crossing, heading, lane);
            Vector2 direction = Roads.Along(heading);
            Vector2 right = Roads.RightOf(heading);

            // Thirty metres down the lane, a little to the right of its middle, pointing a little to the right
            Vector2 at = Roads.Start(leg) + direction * 30f + right * 0.3f;
            (float sin, float cos) = MathF.SinCos(0.1f);
            Vector2 facing = direction * cos + right * sin;

            Assert.True(Roads.TryFind(at, facing, out Leg found, out float along, out float aside, out float askew));
            Assert.Equal(leg, found);
            Assert.Equal(30f, along, 2);
            Assert.Equal(0.3f, aside, 2);
            Assert.Equal(0.1f, askew, 2);
        }
    }

    [Fact]
    public void ACarOnTheWrongSideIsSentToItsOwnSide()
    {
        Crossing crossing = FourWays();
        var leg = new Leg(crossing, Heading.North, 0);
        Vector2 across = Roads.RightOf(Heading.North);

        // In the oncoming lane but heading north: its lane is the one to the right of the centre line
        Vector2 at = Roads.Start(leg) + Roads.Along(Heading.North) * 30f - across * (2f * Roads.LaneOffset(leg));

        Assert.True(Roads.TryFind(at, Roads.Along(Heading.North), out Leg found, out _, out float aside, out _));
        Assert.Equal(Heading.North, found.Heading);
        Assert.Equal(0, found.Lane);
        Assert.True(aside < -1f);
    }

    [Fact]
    public void NoLaneIsFoundOffTheStreetInACrossingOrAcrossTheStreet()
    {
        Crossing crossing = FourWays();
        var leg = new Leg(crossing, Heading.East, 0);
        Vector2 east = Roads.Along(Heading.East);
        Vector2 inLane = Roads.Start(leg) + east * 30f;

        Assert.True(Roads.TryFind(inLane, east, out _, out _, out _, out _));

        // In the middle of the block beside the street
        Assert.False(Roads.TryFind(inLane + Roads.RightOf(Heading.East) * 40f, east, out _, out _, out _, out _));

        // In the middle of the crossing
        Assert.False(Roads.TryFind(crossing.Centre, east, out _, out _, out _, out _));

        // Standing across the street
        Assert.False(Roads.TryFind(inLane, Roads.Along(Heading.North), out _, out _, out _, out _));
    }

    [Fact]
    public void WhereTheCityEndsThereIsNoStreet()
    {
        // Far out at sea, and high in the range: the grid goes on, the streets do not
        Assert.False(Roads.Exists(new Crossing(-30, 0)));
        Assert.False(Roads.Exists(new Crossing(0, -12)));

        for (int z = -14; z <= 10; z++)
        for (int x = -16; x <= 14; x++)
        {
            var crossing = new Crossing(x, z);
            foreach (Heading heading in Enum.GetValues<Heading>())
            {
                if (!Roads.IsOpen(crossing, heading)) continue;

                // A street that is open one way is open the other, and both its ends are there
                Assert.True(Roads.IsOpen(crossing.Towards(heading), Roads.Reverse(heading)));
                Assert.True(Roads.Exists(crossing) && Roads.Exists(crossing.Towards(heading)));
            }
        }
    }
}

/// <summary>Who may drive into a crossing, and in what order</summary>
public class RightOfWayTests
{
    private static readonly Crossing Here = new(0, 0);

    private static Car NewCar() => new() { Body = CarLab.Car(CarKind.Hatchback), Kind = CarKind.Hatchback };

    private static (RightOfWay Rules, Car First, Car Second) Two(Heading firstFrom, Heading firstTo, Heading secondFrom, Heading secondTo)
    {
        var rules = new RightOfWay();
        Car first = NewCar();
        Car second = NewCar();

        rules.Ask(Here, first, firstFrom, firstTo, 0f);
        rules.Ask(Here, second, secondFrom, secondTo, 1f);
        rules.Decide();

        return (rules, first, second);
    }

    [Fact]
    public void NobodyCrossesWithoutAsking()
    {
        var rules = new RightOfWay();
        rules.Decide();

        Assert.False(rules.MayCross(Here, NewCar()));
    }

    [Fact]
    public void CarsComingTheSameWayFollowEachOtherIn()
    {
        (RightOfWay rules, Car first, Car second) = Two(Heading.North, Heading.North, Heading.North, Heading.West);

        Assert.True(rules.MayCross(Here, first));
        Assert.True(rules.MayCross(Here, second));
    }

    [Fact]
    public void CarsFromOppositeEndsPassEachOther()
    {
        (RightOfWay rules, Car first, Car second) = Two(Heading.North, Heading.North, Heading.South, Heading.West);

        // Heading south and leaving west is a turn to the right: it stays on its own side
        Assert.True(rules.MayCross(Here, first));
        Assert.True(rules.MayCross(Here, second));
    }

    [Fact]
    public void ALeftTurnWaitsForWhoeverComesTheOtherWay()
    {
        (RightOfWay rules, Car straight, Car turning) = Two(Heading.North, Heading.North, Heading.South, Heading.East);

        Assert.True(rules.MayCross(Here, straight));
        Assert.False(rules.MayCross(Here, turning));

        rules.Leave(Here, straight);
        rules.Decide();
        Assert.True(rules.MayCross(Here, turning));
    }

    [Fact]
    public void CrossTrafficWaitsItsTurn()
    {
        (RightOfWay rules, Car first, Car second) = Two(Heading.North, Heading.North, Heading.East, Heading.East);

        Assert.True(rules.MayCross(Here, first));
        Assert.False(rules.MayCross(Here, second));

        rules.Leave(Here, first);
        rules.Decide();
        Assert.True(rules.MayCross(Here, second));
    }

    /// <summary>
    /// A car from the side is waiting. A second one coming up behind the car that is in the
    /// crossing could follow it in, but then the one waiting would never get its turn.
    /// </summary>
    [Fact]
    public void WhoeverAskedFirstGoesFirst()
    {
        (RightOfWay rules, Car inside, Car waiting) = Two(Heading.North, Heading.North, Heading.East, Heading.East);

        Car late = NewCar();
        rules.Ask(Here, late, Heading.North, Heading.North, 2f);
        rules.Decide();

        Assert.True(rules.MayCross(Here, inside));
        Assert.False(rules.MayCross(Here, waiting));
        Assert.False(rules.MayCross(Here, late));

        rules.Leave(Here, inside);
        rules.Decide();
        Assert.True(rules.MayCross(Here, waiting));
        Assert.False(rules.MayCross(Here, late));
    }

    [Fact]
    public void ACarThatIsGoneHoldsNobodyUp()
    {
        (RightOfWay rules, Car first, Car second) = Two(Heading.North, Heading.North, Heading.East, Heading.East);

        rules.Forget(first);
        rules.Decide();

        Assert.False(rules.MayCross(Here, first));
        Assert.True(rules.MayCross(Here, second));
    }

    [Fact]
    public void OneCrossingDoesNotHoldUpAnother()
    {
        var rules = new RightOfWay();
        Car first = NewCar();
        Car second = NewCar();

        rules.Ask(Here, first, Heading.North, Heading.North, 0f);
        rules.Ask(new Crossing(1, 0), second, Heading.East, Heading.East, 1f);
        rules.Decide();

        Assert.True(rules.MayCross(Here, first));
        Assert.True(rules.MayCross(new Crossing(1, 0), second));
    }
}

/// <summary>A piece of the city with its traffic, stepped frame by frame without a window</summary>
internal sealed class Streets : IBodyHost, IDisposable
{
    public const float FrameSeconds = 1f / 60f;

    /// <summary>On a sidewalk downtown, next to a crossing of two streets</summary>
    public static readonly Vector3 Player = new(55f, 40f, 82f);

    private readonly CityGenerator _city = new();

    public VoxelWorld World { get; }
    public List<VoxelBody> Standing { get; } = new();
    public Cars Cars { get; }

    /// <summary>Every car that dropped out of traffic, and why</summary>
    public List<(Car Car, string Why)> Left { get; } = new();

    /// <summary>Every time a car on its own hit something hard: where, and the change of speed in metres per second</summary>
    public List<(Vector3 At, float Knock)> Crashes { get; } = new();

    public IReadOnlyList<VoxelBody> Bodies => Standing;

    /// <summary>Where the player is; as a rule on the sidewalk downtown, and elsewhere once they have travelled</summary>
    public Vector3 Where { get; private set; } = Player;

    /// <summary>The player is somewhere else from the next frame on, and the world is there for them</summary>
    public void TravelTo(Vector3 there)
    {
        World.EnsureAround(there, 9);
        Where = there;
    }

    /// <summary>
    /// The city's usual traffic; with <paramref name="quiet"/> a car every three hundred metres
    /// of lane, or one every <paramref name="lanePerCar"/> metres: few enough to have a street each
    /// </summary>
    public Streets(int seed = 7, bool quiet = false, float lanePerCar = 300f)
    {
        World = new VoxelWorld(null, _city, viewDistanceChunks: 9, worldHeight: 256);
        World.EnsureAround(Player, 9);

        Cars = new Cars(this, _city.Materials, CarLab.Materials, new Random(seed));
        Cars.LeftTraffic += (car, why) => Left.Add((car, why));
        Cars.Crashed += (at, knock) => Crashes.Add((at, knock));
        if (quiet) Cars.LaneMetresPerCar = lanePerCar;
    }

    public void AddBody(VoxelBody body) => Standing.Add(body);
    public void RemoveBody(VoxelBody body) => Standing.Remove(body);
    public void WithdrawBody(VoxelBody body) => Standing.Remove(body);

    public void Run(float seconds, Action? eachFrame = null)
    {
        for (int frame = 0; frame < seconds / FrameSeconds; frame++)
        {
            Cars.Update(FrameSeconds, Where, Where + Vector3.UnitY * 1.6f, -Vector3.UnitZ);
            eachFrame?.Invoke();
        }
    }

    /// <summary>Steps until <paramref name="done"/> says so, for at most that many seconds; true if it did</summary>
    public bool RunUntil(Func<bool> done, float atMost, Action? eachFrame = null)
    {
        for (float waited = 0f; waited < atMost && !done(); waited += FrameSeconds)
            Run(FrameSeconds, eachFrame);

        return done();
    }

    /// <summary>Fails with who dropped out of traffic, and why, if anybody did</summary>
    public void NobodyLeftTraffic()
        => Assert.True(Left.Count == 0, string.Join("; ", Left.Select(left => $"a {left.Car.Kind} at {left.Car.Body.Position} left traffic: {left.Why}")));

    /// <summary>The direction a car in traffic is driving in</summary>
    public static Vector3 Heading(Car car)
    {
        car.Route!.Course.At(car.Route.Along, out Vector2 direction);
        return new Vector3(direction.X, 0f, direction.Y);
    }

    /// <summary>
    /// A car in traffic with the street to itself: on a straight lane with
    /// <paramref name="ahead"/> metres of it left, and further from every other car than any
    /// other such car is. What a test does to it then does not get mixed up with its neighbours.
    /// Its lane ends well inside the reach of the traffic, so it is not let go half way through.
    /// </summary>
    public Car Alone(float ahead, Func<Leg, bool>? where = null, float apart = 45f)
    {
        Car? best = null;
        float furthest = 0f;

        foreach (Car car in Cars.All)
        {
            if (car.Route is not { Bending: false } route || route.Speed < 4f) continue;
            if (route.Lane.Length - route.Along < ahead) continue;
            if (where != null && !where(route.Leg)) continue;

            Vector2 end = Roads.End(route.Leg);
            if (Vector2.Distance(end, new Vector2(Player.X, Player.Z)) > 190f) continue;

            float nearest = float.MaxValue;
            foreach (Car other in Cars.All)
                if (other != car)
                    nearest = MathF.Min(nearest, Vector3.Distance(other.Body.Position, car.Body.Position));

            if (nearest <= furthest) continue;
            furthest = nearest;
            best = car;
        }

        Assert.True(best != null && furthest > apart, $"no car has the street to itself: the loneliest is {furthest} m from the next");
        return best!;
    }

    /// <summary>A crate of two metres, to stand in a lane</summary>
    public static VoxelBody Crate(Vector3 centre)
    {
        var crate = new VoxelBody("crate", VoxelBody.ChunkSize, 0.25f);
        for (int y = 12; y < 20; y++)
        for (int z = 12; z < 20; z++)
        for (int x = 12; x < 20; x++)
            crate.Set(x, y, z, BlockRegistry.Stone);

        crate.Position = new Vector3(centre.X, Roads.Level + 1f, centre.Z);
        return crate;
    }

    /// <summary>A wall a metre and a half thick and forty metres wide, across a street and everything beside it</summary>
    public static VoxelBody Wall(Vector3 centre, Vector3 across)
    {
        var wall = new VoxelBody("wall", VoxelBody.ChunkSize, 1.5f);
        bool alongX = MathF.Abs(across.X) > MathF.Abs(across.Z);

        for (int y = 16; y < 18; y++)
        for (int wide = 2; wide < 30; wide++)
            wall.Set(alongX ? wide : 16, y, alongX ? 16 : wide, BlockRegistry.Stone);

        wall.Position = new Vector3(centre.X, Roads.Level + 0.5f, centre.Z) - new Vector3(0.75f, 0f, 0.75f);
        return wall;
    }

    public void Dispose() => World.Dispose();
}

/// <summary>
/// The traffic on the streets, and what becomes of a car when the world around it is changed:
/// it stops for what stands in its way, and it is handed to the physics when the road is gone
/// from under it or a photograph cut something off it.
/// </summary>
public class TrafficTests
{
    private static bool OnTheRoad(Vector3 at)
        => CityGrid.PavementAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z)) is not (Pavement.None or Pavement.Sidewalk);

    /// <summary>
    /// The streets fill within a second of arriving, and no frame of it stalls: the frame of
    /// the arrival takes the nearest cars, and each frame after it a few more, further and
    /// further out. All of them at once was an eighth of a second in which nothing moved.
    /// </summary>
    [Fact]
    public void TheStreetsAroundThePlayerFillFromTheNearestOutwardsWithinASecond()
    {
        using var streets = new Streets();

        var seen = new HashSet<Car>();
        var appearedAt = new List<(int Frame, float Distance)>();
        int most = 0;

        for (int frame = 0; frame < 60; frame++)
        {
            streets.Run(Streets.FrameSeconds);

            int appeared = 0;
            foreach (Car car in streets.Cars.All)
            {
                if (!seen.Add(car)) continue;
                appeared++;

                Vector3 at = car.Body.Position;
                Vector3 heading = Streets.Heading(car);
                appearedAt.Add((frame, Vector3.Distance(at, Streets.Player)));

                Assert.True(Vector3.Distance(at, Streets.Player) < 285f);
                Assert.True(Vector3.Distance(at, Streets.Player) > 20f);
                Assert.True(OnTheRoad(at));

                // In the middle of a lane, pointing along it, standing on the road
                Assert.True(Roads.TryFind(new Vector2(at.X, at.Z), new Vector2(heading.X, heading.Z), out _, out _, out float aside, out float askew));
                Assert.InRange(aside, -0.01f, 0.01f);
                Assert.InRange(askew, -0.01f, 0.01f);
                Assert.InRange(CarLab.WheelsAt(car.Body) - Roads.Level, -0.001f, 0.001f);
            }

            if (frame == 0) Assert.InRange(appeared, Cars.AppearOnArrival / 2, Cars.AppearOnArrival);
            else most = Math.Max(most, appeared);
        }

        Assert.InRange(most, 1, Cars.AppearWhileFilling);
        Assert.True(streets.Cars.InTraffic > 60, $"only {streets.Cars.InTraffic} cars");
        Assert.Equal(streets.Cars.InTraffic, streets.Cars.All.Count);

        // The nearest first: what the arrival itself put down is nearer than what came last
        int last = appearedAt.Max(car => car.Frame);
        float atArrival = appearedAt.Where(car => car.Frame == 0).Average(car => car.Distance);
        float atTheEnd = appearedAt.Where(car => car.Frame > last - 8).Average(car => car.Distance);

        float furthestAtArrival = appearedAt.Where(car => car.Frame == 0).Max(car => car.Distance);

        Assert.True(furthestAtArrival < 175f, $"a car of the arrival appeared {furthestAtArrival} m away");
        Assert.True(atArrival + 40f < atTheEnd, $"the first cars were {atArrival} m away on average, the last {atTheEnd} m");
    }

    /// <summary>
    /// Once the streets have filled, the arrival is over: from then on a car only appears where
    /// the player cannot see it happen, far off or behind them, and never close by.
    /// </summary>
    [Fact]
    public void OnceTheStreetsAreFullCarsOnlyAppearOutOfSight()
    {
        using var streets = new Streets();
        streets.Run(2f);

        var seen = new HashSet<Car>(streets.Cars.All);
        Vector3 eye = Streets.Player + Vector3.UnitY * 1.6f;
        int appeared = 0;

        streets.Run(40f, () =>
        {
            foreach (Car car in streets.Cars.All)
            {
                if (!seen.Add(car)) continue;
                appeared++;

                Vector3 to = car.Body.Position - eye;
                float distance = to.Length();
                bool inView = Vector3.Dot(to / distance, -Vector3.UnitZ) > 0.55f;

                Assert.True(distance > 40f, $"a car appeared {distance} m from the player");
                Assert.False(inView && distance < 160f, $"a car appeared in plain sight, {distance} m away");
            }
        });

        Assert.True(appeared > 5, $"only {appeared} cars appeared in forty seconds");
    }

    /// <summary>
    /// Travelling from one busy place to another: the cars of the place left behind are let go
    /// at once, and the streets of the new place get theirs. Counted in, the old ones stood in
    /// for them, and the player arrived in streets that were empty wherever they looked.
    /// </summary>
    [Fact]
    public void ArrivingFromABusyPlaceTheStreetsFillJustTheSame()
    {
        using var streets = new Streets();
        streets.Run(1f);
        Assert.True(streets.Cars.InTraffic > 60);

        Vector3 there = Streets.Player + new Vector3(0f, 0f, 4 * CityGrid.PitchZ);
        streets.TravelTo(there);
        streets.Run(Streets.FrameSeconds);

        Assert.InRange(streets.Cars.All.Count, Cars.AppearOnArrival / 2, Cars.AppearOnArrival);
        Assert.All(streets.Cars.All, car => Assert.True(Vector3.Distance(car.Body.Position, there) < 175f));
        Assert.Equal(streets.Cars.All.Count, streets.Standing.Count);

        streets.Run(1f);
        Assert.True(streets.Cars.InTraffic > 60, $"only {streets.Cars.InTraffic} cars");
        Assert.All(streets.Cars.All, car => Assert.True(Vector3.Distance(car.Body.Position, there) < 285f));
    }

    /// <summary>
    /// Two minutes of a hundred cars: nobody drops out of traffic, nobody leaves the road,
    /// nobody touches anybody, and nobody is left standing at a crossing for good.
    /// </summary>
    [Theory]
    [InlineData(7)]
    [InlineData(2026)]
    public void TrafficFlowsWithoutACrashOrAJam(int seed)
    {
        using var streets = new Streets(seed);

        float closest = float.MaxValue;
        double speeds = 0;
        int samples = 0;
        int frame = 0;
        var standingSince = new Dictionary<Car, int>();

        streets.Run(120f, () =>
        {
            if (++frame % 6 != 0) return;

            IReadOnlyList<Car> cars = streets.Cars.All;
            for (int i = 0; i < cars.Count; i++)
            {
                Car car = cars[i];
                Vector3 at = car.Body.Position;

                Assert.True(OnTheRoad(at), $"{car.Kind} is off the road at {at}");
                Assert.True(car.Route is not { Bending: true, MayCross: false }, $"{car.Kind} is in a crossing without leave at {at}");
                Assert.True(car.Route is not { Swerve: not 0f }, $"{car.Kind} is going round something at {at}, in a city where nothing stands in the road");

                speeds += car.Velocity.Length();
                samples++;

                if (car.Velocity.Length() > 0.3f) standingSince.Remove(car);
                else standingSince.TryAdd(car, frame);

                for (int j = i + 1; j < cars.Count; j++)
                    closest = MathF.Min(closest, Vector3.Distance(at, cars[j].Body.Position));
            }
        });

        streets.NobodyLeftTraffic();

        // Side by side in the two inner lanes of a boulevard two cars pass at three metres; nose to tail they keep more
        Assert.True(closest > 2.9f, $"two cars came within {closest} m");
        Assert.True(speeds / samples > 3.5, $"the traffic averaged {speeds / samples} m/s");

        int longest = standingSince.Count == 0 ? 0 : standingSince.Values.Max(since => frame - since);
        Assert.True(longest < 30 * 60, $"a car has been standing for {longest / 60} s");
    }

    [Fact]
    public void ACarGoesRoundWhatStandsInItsLane()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 90f, where: leg => !Roads.IsBoulevard(leg.From, leg.Heading));
        Vector3 heading = Streets.Heading(car);
        Leg lane = car.Route!.Leg;

        VoxelBody crate = Streets.Crate(car.Body.Position + heading * 30f);
        streets.AddBody(crate);

        float nearest = float.MaxValue;
        float furthestAside = 0f;

        // It may have to wait for the oncoming lane to be free; then out into it, past the crate with room to spare, and back
        bool past = streets.RunUntil(() => car.Route is { Swerve: 0f } && Vector3.Dot(car.Body.Position - crate.Position, heading) > 10f, atMost: 60f, () =>
        {
            if (car.Route is not { } route) return;

            nearest = MathF.Min(nearest, Vector3.Distance(car.Body.Position with { Y = 0f }, crate.Position with { Y = 0f }));
            furthestAside = MathF.Min(furthestAside, route.Aside);
        });

        streets.NobodyLeftTraffic();
        Assert.NotNull(car.Route);
        Assert.True(past, "it is not past the crate");
        Assert.InRange(furthestAside, -4.01f, -3.9f);
        Assert.True(nearest > 2.3f, $"it came within {nearest} m of the middle of the crate");

        Assert.Equal(lane.Heading, car.Route.Bending ? lane.Heading : car.Route.Leg.Heading);
        Assert.Equal(0f, car.Route.Swerve);
        Assert.Equal(0f, car.Route.Aside);
    }

    [Fact]
    public void OnABoulevardACarChangesLaneToGetRound()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 90f, where: leg => Roads.IsBoulevard(leg.From, leg.Heading));
        Vector3 heading = Streets.Heading(car);
        Leg lane = car.Route!.Leg;

        VoxelBody crate = Streets.Crate(car.Body.Position + heading * 30f);
        streets.AddBody(crate);

        float least = 0f, most = 0f;
        bool past = streets.RunUntil(() => car.Route is { Swerve: 0f } && Vector3.Dot(car.Body.Position - crate.Position, heading) > 10f, atMost: 60f, () =>
        {
            if (car.Route is not { } route) return;

            least = MathF.Min(least, route.Aside);
            most = MathF.Max(most, route.Aside);
        });

        streets.NobodyLeftTraffic();
        Assert.NotNull(car.Route);
        Assert.True(past, "it is not past the crate");

        // Into the other lane going its way: outwards from next to the centre line, inwards from the kerb
        if (lane.Lane == 0) Assert.True(most > 3.9f && least == 0f, $"from the inner lane it went {least} to {most} m aside");
        else Assert.True(least < -3.9f && most == 0f, $"from the outer lane it went {least} to {most} m aside");
    }

    /// <summary>
    /// Twenty-four metres of crates in a lane, with the lane beside them free. A car does not
    /// set out along something that long on the wrong side of the road: it waits.
    /// </summary>
    [Fact]
    public void SomethingTooLongToGetRoundIsWaitedBehind()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 100f, where: leg => !Roads.IsBoulevard(leg.From, leg.Heading));
        Vector3 heading = Streets.Heading(car);
        Vector3 first = car.Body.Position + heading * 30f;

        for (int i = 0; i < 12; i++)
            streets.AddBody(Streets.Crate(first + heading * (i * 2f)));

        streets.Run(12f);

        Assert.NotNull(car.Route);
        Assert.Equal(0f, car.Route.Speed);
        Assert.Equal(0f, car.Route.Aside);
        streets.NobodyLeftTraffic();
        Assert.InRange(Vector3.Dot(first - car.Body.Position, heading) - 1f - car.HalfLength, 0.8f, 4.5f);
    }

    /// <summary>
    /// A crate a few metres before the line of a crossing. There is no room to get round it and
    /// back into the lane before the crossing, and nobody goes into a crossing from the wrong lane.
    /// </summary>
    [Fact]
    public void RightBeforeACrossingNobodyGoesRound()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 60f, where: leg => !Roads.IsBoulevard(leg.From, leg.Heading));
        Vector3 heading = Streets.Heading(car);
        Route route = car.Route!;

        float toLine = route.Lane.Length - route.Along - Roads.LineBefore(route.Leg) - car.HalfLength;
        VoxelBody crate = Streets.Crate(car.Body.Position + heading * (car.HalfLength + toLine - 8f));
        streets.AddBody(crate);

        // The lane may be long: time enough to get there, and then some to make up its mind
        float furthestAside = 0f;
        streets.Run(24f, () => furthestAside = MathF.Max(furthestAside, MathF.Abs(car.Route?.Aside ?? 0f)));

        float behind = Vector3.Dot(crate.Position - car.Body.Position, heading) - 1f - car.HalfLength;
        Assert.NotNull(car.Route);
        Assert.False(car.Route.Bending);
        Assert.True(car.Route.Speed == 0f, $"it drives at {car.Route.Speed} m/s, {behind} m behind the crate");
        Assert.True(furthestAside == 0f, $"it went {furthestAside} m aside");
        streets.NobodyLeftTraffic();
        Assert.InRange(behind, 0.8f, 4.5f);
    }

    /// <summary>
    /// The same crate before a crossing, on a boulevard. The lane beside it goes the same way,
    /// so there is nothing to come back from: the car moves over and stays over, through the
    /// crossing and beyond.
    /// </summary>
    [Fact]
    public void OnABoulevardACarChangesLaneRightUpToACrossing()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 60f, where: leg => Roads.IsBoulevard(leg.From, leg.Heading));
        Vector3 heading = Streets.Heading(car);
        Route route = car.Route!;
        Leg lane = route.Leg;

        float toLine = route.Lane.Length - route.Along - Roads.LineBefore(route.Leg) - car.HalfLength;
        VoxelBody crate = Streets.Crate(car.Body.Position + heading * (car.HalfLength + toLine - 8f));
        streets.AddBody(crate);

        int changedTo = -1;
        bool past = streets.RunUntil(() => Vector3.Dot(car.Body.Position - crate.Position, heading) > 6f || car.Route?.Leg.From != lane.From, atMost: 60f, () =>
        {
            if (car.Route is { } now && now.Leg.From == lane.From && now.Leg.Lane != lane.Lane) changedTo = now.Leg.Lane;
        });

        streets.NobodyLeftTraffic();
        Assert.True(past, "it is still behind the crate");
        Assert.Equal(1 - lane.Lane, changedTo);
    }

    [Fact]
    public void WhereThereIsNoWayRoundACarWaitsAndDrivesOnWhenTheWayIsFree()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 70f);
        Vector3 heading = Streets.Heading(car);

        VoxelBody wall = Streets.Wall(car.Body.Position + heading * 30f, new Vector3(-heading.Z, 0f, heading.X));
        streets.AddBody(wall);

        streets.Run(10f);

        float bumperToWall = Vector3.Dot(wall.Position - car.Body.Position, heading) - car.HalfLength;
        Assert.NotNull(car.Route);
        Assert.True(car.Route.Speed == 0f, $"it drives at {car.Route.Speed} m/s, {bumperToWall} m from the wall, {car.Route.Aside} m aside, sees {car.Route.Ahead} at {car.Route.Gap}");
        Assert.Equal(0f, car.Route.Aside);
        Assert.InRange(bumperToWall, 0.8f, 4.5f);
        Assert.DoesNotContain(streets.Left, left => left.Car == car);

        Vector3 stopped = car.Body.Position;
        streets.RemoveBody(wall);
        streets.Run(6f);

        Assert.NotNull(car.Route);
        Assert.True(Vector3.Distance(stopped, car.Body.Position) > 8f);
    }

    /// <summary>
    /// Looking ahead keeps a car from driving into things. What it cannot see, something put
    /// down against its flank, it feels: a car in traffic that touches anything solid is no
    /// longer driven along its lane, it is a body among bodies.
    /// </summary>
    [Fact]
    public void ACarThatTouchesSomethingIsNoLongerOnRails()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 60f);
        Vector3 heading = Streets.Heading(car);
        var right = new Vector3(-heading.Z, 0f, heading.X);

        // A post half a metre thick, a little to the right of the middle of its lane: between
        // the lines along which a driver looks ahead
        var post = new VoxelBody("post", VoxelBody.ChunkSize, 0.25f);
        for (int y = 8; y < 24; y++)
        for (int z = 15; z < 17; z++)
        for (int x = 15; x < 17; x++)
            post.Set(x, y, z, BlockRegistry.Stone);

        post.Position = car.Body.Position + heading * 12f + right * 0.4f;
        streets.AddBody(post);

        streets.Run(2.5f);

        Assert.Contains(streets.Left, left => left.Car == car && left.Why.Contains("ran into"));
        Assert.NotNull(car.Physics);
    }

    [Fact]
    public void ACarFallsIntoAHoleDugUnderIt()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 40f);
        Vector3 at = car.Body.Position;

        // The road is gone, six metres deep, for five metres all round
        for (int x = (int)at.X - 5; x <= (int)at.X + 5; x++)
        for (int z = (int)at.Z - 5; z <= (int)at.Z + 5; z++)
        for (int y = (int)Roads.Level - 6; y < (int)Roads.Level; y++)
            streets.World.SetBlock(x, y, z, BlockRegistry.Air);

        streets.Run(0.1f);
        Assert.Contains(streets.Left, left => left.Car == car && left.Why.Contains("road is gone"));
        Assert.NotNull(car.Physics);

        float deepest = float.MaxValue;
        streets.Run(8f, () => deepest = MathF.Min(deepest, car.Body.Position.Y));

        // It went down into the hole, and no further than its floor
        Assert.True(car.Body.Position.Y < Roads.Level - 2f, $"it is at {car.Body.Position.Y}");
        Assert.True(deepest > Roads.Level - 6.5f, $"it went down to {deepest}");
        Assert.Contains(car, streets.Cars.All);
    }

    [Fact]
    public void TrafficStopsAtTheEdgeOfAHole()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 70f);
        Vector3 heading = Streets.Heading(car);
        Vector3 hole = car.Body.Position + heading * 35f;

        for (int x = (int)hole.X - 5; x <= (int)hole.X + 5; x++)
        for (int z = (int)hole.Z - 5; z <= (int)hole.Z + 5; z++)
        for (int y = (int)Roads.Level - 6; y < (int)Roads.Level; y++)
            streets.World.SetBlock(x, y, z, BlockRegistry.Air);

        streets.Run(12f);

        // Seen in good time, a hole is something to stop for
        Assert.NotNull(car.Route);
        Assert.Equal(0f, car.Route.Speed);
        Assert.DoesNotContain(streets.Left, left => left.Car == car);

        float toEdge = Vector3.Dot(hole - car.Body.Position, heading) - 5f - car.HalfLength;
        Assert.InRange(toEdge, 0.5f, 6f);
    }
}

/// <summary>
/// Cars and the camera. A photograph copies a car and may cut it anywhere; put down, the copy
/// goes on by what the picture took along. The steps here are the ones the game's photograph
/// takes, without its renderer: copy what is inside the frame, cut away what is inside the frame
/// at the other place, and move the copies there.
/// </summary>
public class PhotographedCarTests
{
    private const float TanHalf = 0.45f;
    private const float PreciseReach = 50f;

    /// <summary>What a photograph holds: its pieces, and for every body it copied the copy</summary>
    private sealed record Photo(List<VoxelBody> Pieces, Dictionary<VoxelBody, VoxelBody> Copies, CameraPose From, float Near, float Depth);

    /// <summary>A frame along the street from <paramref name="metres"/> behind a car, a metre above the road</summary>
    private static CameraPose Behind(Car car, float metres)
    {
        Vector3 heading = Streets.Heading(car);
        Vector3 at = car.Body.Position;

        return CameraPose.FromLook(new Vector3(at.X, Roads.Level + 1f, at.Z) - heading * metres, heading, Vector3.UnitY);
    }

    private static Photo Take(Streets streets, CameraPose from, float near, float depth)
    {
        FrustumVolume volume = FrustumVolume.FromPose(from, TanHalf, TanHalf, near, depth);
        var pieces = new List<VoxelBody>();
        var copies = new Dictionary<VoxelBody, VoxelBody>();

        if (streets.World.CopyInside(volume, "photo", PreciseReach) is { } terrain) pieces.Add(terrain);

        foreach (VoxelBody body in streets.Standing)
        {
            if (body.CopyInside(volume, PreciseReach) is not { } copy) continue;

            pieces.Add(copy);
            copies[body] = copy;
            streets.Cars.Photographed(body, copy);
        }

        return new Photo(pieces, copies, from, near, depth);
    }

    /// <summary>Puts a photograph down as seen from <paramref name="to"/>, the way the game does; with <paramref name="only"/>, just that one of its pieces</summary>
    private static Photograph.Placement Place(Streets streets, Photo photo, CameraPose to, VoxelBody? only = null)
    {
        List<VoxelBody> pieces = only != null ? new List<VoxelBody> { only } : photo.Pieces;

        Photograph.Placement placement = Photograph.Placement.Put(streets, pieces, photo.From, to, TanHalf, photo.Near, photo.Depth, PreciseReach);
        streets.Cars.Placed(placement);
        return placement;
    }

    /// <summary>Takes a photograph back, the way the game does</summary>
    private static void TakeBack(Streets streets, Photograph.Placement placement)
    {
        placement.TakeBack();
        streets.Cars.TakenBack(placement);
    }

    /// <summary>A quiet street after a few seconds of traffic, and a car on it with nobody near</summary>
    private static (Streets Streets, Car Car, Vector3 Heading) OpenRoad()
    {
        // A handful of cars in all: nobody else is to be within what a photograph of this one, put down thirty metres on, reaches
        var streets = new Streets(quiet: true, lanePerCar: 900f);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 100f, apart: 70f);
        return (streets, car, Streets.Heading(car));
    }

    private static CameraPose Moved(CameraPose pose, Vector3 by) => new(pose.Position + by, pose.Rotation);

    [Fact]
    public void AWholePhotographedCarGoesBackIntoTraffic()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 22f);
        Place(streets, photo, Moved(from, heading * 30f));

        Car copy = streets.Cars.CarOf(photo.Copies[car.Body])!;
        Assert.True(copy.Whole);
        Assert.True(copy.Placed);
        Assert.Equal(car.Kind, copy.Kind);

        // Put down in a lane, on its wheels, at the speed of the traffic: it is traffic again at once
        streets.Run(2f);
        Assert.NotNull(copy.Route);

        float leaning = 1f;
        streets.Run(15f, () => leaning = MathF.Min(leaning, Vector3.Transform(Vector3.UnitY, copy.Body.Rotation).Y));

        Assert.NotNull(copy.Route);
        Assert.NotNull(car.Route);
        streets.NobodyLeftTraffic();
        Assert.True(leaning > 0.999f);
    }

    /// <summary>
    /// A boulevard photographed from the corner of a crossing and put down along the street
    /// that crosses it, a quarter turn on. It lies flush, but its grid does not quite meet the
    /// street's, and where the side of the frame slants across the lanes there are gaps a hand
    /// wide and as deep as the piece. Traffic took those for holes and for something in its way.
    /// </summary>
    [Fact]
    public void TrafficDrivesOverTheSeamsOfAPieceOfStreetPutDown()
    {
        using var streets = new Streets(seed: 11);
        streets.Run(4f);

        var eye = new Vector3(-39.5f, Roads.Level + 1.62f, -63.5f);
        CameraPose from = CameraPose.FromLook(eye, new Vector3(-48f, 41.2f, -200f) - eye, Vector3.UnitY);
        CameraPose to = CameraPose.FromLook(eye, new Vector3(100f, 41.2f, -72f) - eye, Vector3.UnitY);

        // Only the street itself is put down: the cars in the picture would drive about and get in the way of what this is about
        Photo photo = Take(streets, from, near: 0.3f, depth: 60f);
        VoxelBody street = photo.Pieces[0];
        Assert.DoesNotContain(street, photo.Copies.Values);

        Place(streets, photo, to, only: street);
        int cut = streets.Left.Count;

        // The two lanes going west along the street it now lies on, and where along them the road is missing
        float[] lanes = { -73.5f, -77.5f };
        var space = new CarSpace(streets.World, new CityGenerator().Materials, _ => Vector3.Zero);
        space.Refresh(streets.Standing.Where(body => streets.Cars.CarOf(body) == null).ToList());
        space.Focus(new Vector3(-12f, Roads.Level, -75f), 60f, null);

        var gapAt = new Dictionary<float, float>();
        int gaps = 0;
        foreach (float lane in lanes)
        for (float x = -30f; x <= 5f; x += 0.02f)
        {
            if (space.IsSolid(new Vector3(x, Roads.Level - 0.3f, lane), out _)) continue;

            gaps++;
            gapAt[lane] = x;
        }

        Assert.True(gaps >= 10 && gapAt.Count == lanes.Length, $"only {gaps * 2} cm of gap in {gapAt.Count} lanes: this test would test nothing");

        // Every car that comes down those lanes drives over the gap in its lane as if it were not there
        var before = new HashSet<Car>();
        var over = new HashSet<Car>();
        streets.Run(25f, () =>
        {
            foreach (Car car in streets.Cars.All)
            {
                if (car.Route is not { } route) continue;

                Vector3 at = car.Body.Position;
                foreach (float lane in lanes)
                {
                    if (MathF.Abs(at.Z - lane) > 0.5f) continue;

                    float toGap = at.X - gapAt[lane];
                    if (toGap is > 4f and < 30f) before.Add(car);
                    if (toGap < -4f && before.Contains(car)) over.Add(car);

                    if (MathF.Abs(toGap) < 12f)
                        Assert.True(route.Swerve == 0f, $"a {car.Kind} goes round the gap at {at}");
                }
            }
        });

        Assert.True(over.Count > 0, "no car came down the lanes");
        Assert.True(streets.Left.Count == cut, string.Join("; ", streets.Left.Skip(cut).Select(left => $"a {left.Car.Kind} at {left.Car.Body.Position} left traffic: {left.Why}")));
    }

    /// <summary>How many spots along a stretch of lane are not road: a gap in it, a step up, or a ramp</summary>
    private static int Unevenness(Streets streets, Vector3 from, Vector3 heading, float length)
    {
        var space = new CarSpace(streets.World, new CityGenerator().Materials, _ => Vector3.Zero);
        space.Refresh(streets.Standing.Where(body => streets.Cars.CarOf(body) == null).ToList());
        space.Focus(from + heading * (length * 0.5f), length, null);

        var right = new Vector3(-heading.Z, 0f, heading.X);
        int uneven = 0;

        for (float along = 0f; along <= length; along += 0.1f)
        foreach (float aside in new[] { -0.75f, 0f, 0.75f })
        {
            Vector3 spot = from + heading * along + right * aside;
            bool road = space.IsSolid(new Vector3(spot.X, Roads.Level - 0.05f, spot.Z), out _);
            bool clear = !space.IsSolid(new Vector3(spot.X, Roads.Level + 0.05f, spot.Z), out _);
            if (!road || !clear) uneven++;
        }

        return uneven;
    }

    /// <summary>
    /// What snapping is for. A stretch of street is photographed and held up seventeen metres
    /// further on to carry the street on, by a hand that is a little off in every way: three
    /// degrees round, four degrees down, two degrees rolled, a hand's breadth too high and to
    /// the side. Put down as held, the street comes down as a ramp. Straightened, it lies block
    /// on block: not a spot along the lane that is not level road, and the traffic drives on.
    /// </summary>
    [Fact]
    public void AStreetHeldALittleOffStillCarriesOnStraight()
    {
        int Carry(bool straightened)
        {
            (Streets streets, Car car, Vector3 heading) = OpenRoad();
            using Streets closing = streets;

            Vector3 at = car.Body.Position;
            var right = new Vector3(-heading.Z, 0f, heading.X);
            var eye = new Vector3(at.X, Roads.Level + 1.62f, at.Z) + heading * 20f;

            CameraPose taken = CameraPose.FromLook(eye, heading - Vector3.UnitY * 0.1f, Vector3.UnitY);
            Photo photo = Take(streets, taken, near: 0.3f, depth: 30f);

            (float sin, float cos) = MathF.SinCos(3f * MathF.PI / 180f);
            var turned = new Vector3(heading.X * cos - heading.Z * sin, -0.17f, heading.X * sin + heading.Z * cos);
            CameraPose held = CameraPose.FromLook(eye + heading * 17.4f + right * 0.3f + Vector3.UnitY * 0.2f, turned, Vector3.UnitY, roll: 0.035f);

            CameraPose put = held;
            if (straightened)
            {
                put = PrintSnap.Apply(taken, held, out Snap snap);
                Assert.Equal(Snap.Square, snap);
            }

            Place(streets, photo, put);
            int uneven = Unevenness(streets, eye + heading * 17f, heading, 30f);

            if (straightened)
            {
                streets.Run(10f);
                streets.NobodyLeftTraffic();
                Assert.NotNull(car.Route);
            }

            return uneven;
        }

        Assert.True(Carry(straightened: false) > 100, "put down as held the street lies level too: this test tests nothing");
        Assert.Equal(0, Carry(straightened: true));
    }

    /// <summary>
    /// The same street, carried on by a player who hovers on the jetpack: the print is held
    /// straight enough, but 1.3 metres too high. Straightened alone, the street comes down a
    /// block above the one it was to carry on, a step right across both lanes. Set on the
    /// ground as well, it lies flush, and the traffic drives on over it.
    /// </summary>
    [Fact]
    public void AStreetHeldABlockTooHighIsSetDownOnTheStreet()
    {
        int Carry(bool onTheGround)
        {
            (Streets streets, Car car, Vector3 heading) = OpenRoad();
            using Streets closing = streets;

            Vector3 at = car.Body.Position;
            var eye = new Vector3(at.X, Roads.Level + 1.62f, at.Z) + heading * 20f;

            CameraPose taken = CameraPose.FromLook(eye, heading - Vector3.UnitY * 0.1f, Vector3.UnitY);
            Photo photo = Take(streets, taken, near: 0.3f, depth: 30f);

            CameraPose held = CameraPose.FromLook(eye + heading * 17.4f + Vector3.UnitY * 1.3f, heading - Vector3.UnitY * 0.13f, Vector3.UnitY, roll: 0.03f);
            CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);
            Assert.Equal(Snap.Square, snap);
            Assert.Equal(1f, put.Position.Y - taken.Position.Y, 3);

            if (onTheGround)
            {
                List<Vector3> floors = Footing.RimFloors(taken, TanHalf, photo.Near, photo.Depth, Footing.SolidIn(photo.Pieces));
                int settled = Footing.Settle(floors, taken, put, Footing.SolidIn(streets.World, streets.Standing));

                Assert.Equal(-1, settled);
                put = Moved(put, Vector3.UnitY * settled);
            }

            Place(streets, photo, put);
            int uneven = Unevenness(streets, eye + heading * 17f, heading, 30f);

            if (onTheGround)
            {
                streets.Run(10f);
                streets.NobodyLeftTraffic();
                Assert.NotNull(car.Route);
            }

            return uneven;
        }

        Assert.True(Carry(onTheGround: false) > 100, "a block too high the street lies flush too: this test tests nothing");
        Assert.Equal(0, Carry(onTheGround: true));
    }

    /// <summary>
    /// A car put down two metres before the line of a crossing, rolling. It becomes traffic
    /// there, and like all traffic it is in the crossing only once it has been let in; here the
    /// crossing is empty and lets it in at once.
    /// </summary>
    [Fact]
    public void ACarPutDownRightBeforeACrossingJoinsTheTrafficThere()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        float toLine = car.Route!.Lane.Length - car.Route.Along - Roads.LineBefore(car.Route.Leg) - car.HalfLength;

        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 22f);
        Place(streets, photo, Moved(from, heading * MathF.Round(toLine - 2f)));

        Car copy = streets.Cars.CarOf(photo.Copies[car.Body])!;
        bool joined = false;

        streets.Run(6f, () =>
        {
            if (copy.Route is not { } route) return;

            joined = true;
            Assert.True(!route.Bending || route.MayCross, "it is in the crossing without leave");
        });

        Assert.True(joined, $"it never joined: it is {(copy.Physics is { } own ? $"on its own at {own.Velocity.Length()} m/s, asleep {own.Asleep}, given up {copy.GaveUp}, holding {copy.Holding}" : "gone")}");
        streets.NobodyLeftTraffic();
    }

    [Fact]
    public void ThePhotographedFrontHalfDrivesOnByItself()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        // The near end of the frame goes through the middle of the car: engine and front wheels are in the picture
        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 12f, depth: 30f);
        Place(streets, photo, Moved(from, heading * 30f));

        Car half = streets.Cars.CarOf(photo.Copies[car.Body])!;
        CarAnatomy anatomy = half.Physics!.Anatomy;

        Assert.False(half.Whole);
        Assert.True(anatomy.HasEngine);
        Assert.Equal(2, anatomy.WholeWheels);
        Assert.InRange(anatomy.Mass, 500f, 900f);

        Vector3 start = half.Body.Position;
        streets.Run(5f);

        Assert.True(Vector3.Dot(half.Body.Position - start, heading) > 15f, $"it got {Vector3.Dot(half.Body.Position - start, heading)} m");

        // Half a car is never traffic again, and the whole one behind it does not run into it
        streets.Run(10f);
        Assert.Null(half.Route);
        Assert.NotNull(car.Route);
        streets.NobodyLeftTraffic();
    }

    [Fact]
    public void ThePhotographedRearHalfRollsOutAndStays()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        // The far end of the frame goes through the middle of the car: no engine in the picture
        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 12f);
        Place(streets, photo, Moved(from, heading * 30f));

        Car half = streets.Cars.CarOf(photo.Copies[car.Body])!;
        CarAnatomy anatomy = half.Physics!.Anatomy;

        Assert.False(anatomy.HasEngine);
        Assert.False(anatomy.Drives);
        Assert.Equal(2, anatomy.WholeWheels);

        // It has the speed the car had, and nothing to keep it up: it rolls out, dragging its open end
        Vector3 start = half.Body.Position;
        Assert.True(half.Physics.Velocity.Length() > 4f);

        streets.Run(14f);

        Assert.True(half.Physics.Asleep, $"still rolling at {half.Physics.Velocity.Length()} m/s");
        Assert.InRange(Vector3.Dot(half.Body.Position - start, heading), 2f, 50f);

        // The car it was copied from comes up behind it, waits while it rolls, and drives round it once it lies still
        streets.Run(10f);

        Assert.NotNull(car.Route);
        streets.NobodyLeftTraffic();
        Assert.True(Vector3.Dot(car.Body.Position - half.Body.Position, heading) > 5f || car.Route.Leg.Heading != Roads.Reverse(car.Route.Leg.Heading) && car.Route.Bending,
            "the car is still behind the half");
    }

    [Fact]
    public void ACarPutDownInTheAirFallsLandsAndDrivesOn()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        // A frame that ends just behind the car, put down so high that all of it is air: the
        // frame makes room for itself, and one that reached the ground would dig the car a pit to land in
        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 15f);
        VoxelBody body = photo.Copies[car.Body];
        Place(streets, photo, Moved(from, heading * 30f + Vector3.UnitY * 7f), only: body);

        Car copy = streets.Cars.CarOf(body)!;
        float height = body.Position.Y;
        Assert.NotNull(copy.Physics);

        float lowest = float.MaxValue;
        streets.Run(0.5f, () => lowest = MathF.Min(lowest, body.Position.Y));
        Assert.True(body.Position.Y < height - 1.5f, "it hangs in the air");
        Assert.Null(copy.Route);

        streets.Run(8f, () => lowest = MathF.Min(lowest, body.Position.Y));

        Assert.NotNull(copy.Route);
        Assert.True(lowest > car.Body.Position.Y - 0.2f, $"it went {car.Body.Position.Y - lowest} m into the road");
    }

    [Fact]
    public void ACarPutDownOnItsRoofStaysThere()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 22f);
        VoxelBody body = photo.Copies[car.Body];

        // The print turned half round in the hand
        CameraPose to = CameraPose.FromLook(from.Position + heading * 30f, heading, Vector3.UnitY, roll: MathF.PI);
        Place(streets, photo, to, only: body);

        Car copy = streets.Cars.CarOf(body)!;
        streets.Run(10f);

        Assert.Null(copy.Route);
        // Wheels in the air; how flat it lies depends on the car, a pickup rests on its cab and the walls of its bed
        Assert.True(copy.Physics!.Up.Y < -0.6f, $"it lies with its up at {copy.Physics.Up.Y}");
        Assert.True(copy.Physics.Asleep, $"it still moves at {copy.Physics.Velocity.Length()} m/s");
        Assert.True(copy.GaveUp, "its driver has not given up");
        Assert.Equal(0, copy.Physics.WheelsDown);
    }

    [Fact]
    public void APhotographKeepsTheSpeedOfACarAndTurnsItWithThePicture()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        float speed = car.Velocity.Length();
        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 22f);
        VoxelBody body = photo.Copies[car.Body];

        // Put down high up, looking a quarter turn to the right of where the picture was taken
        var turned = new Vector3(-heading.Z, 0f, heading.X);
        Place(streets, photo, CameraPose.FromLook(from.Position + Vector3.UnitY * 20f, turned, Vector3.UnitY), only: body);

        Car copy = streets.Cars.CarOf(body)!;

        Assert.True(speed > 4f);
        Assert.True(Vector3.Distance(copy.Physics!.Velocity, turned * speed) < 0.01f);
        Assert.True(Vector3.Dot(copy.Physics.Forward, turned) > 0.999f);
    }

    [Fact]
    public void ACarThatLosesItsRearToAPhotographDrivesOnWithTheRest()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        // A picture of nothing, put down over the rear half of the car and the road behind it
        CameraPose over = Behind(car, 12f);
        Place(streets, new Photo(new List<VoxelBody>(), new Dictionary<VoxelBody, VoxelBody>(), over, 0.3f, 12f), over);

        Assert.Contains(streets.Left, left => left.Car == car && left.Why.Contains("cut"));
        Assert.False(car.Whole);
        Assert.True(car.Physics!.Anatomy.HasEngine);
        Assert.Equal(2, car.Physics.Anatomy.WholeWheels);

        Vector3 start = car.Body.Position;
        streets.Run(5f);

        Assert.True(Vector3.Dot(car.Body.Position - start, heading) > 15f);
        Assert.Null(car.Route);
    }

    [Fact]
    public void ACarThatLosesItsFrontToAPhotographComesToAStop()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        // The same from the front: engine and front wheels are gone, and so is the road just ahead
        Vector3 at = car.Body.Position;
        CameraPose over = CameraPose.FromLook(new Vector3(at.X, Roads.Level + 1f, at.Z) + heading * 12f, -heading, Vector3.UnitY);
        Place(streets, new Photo(new List<VoxelBody>(), new Dictionary<VoxelBody, VoxelBody>(), over, 0.3f, 12f), over);

        Assert.Contains(streets.Left, left => left.Car == car);
        Assert.False(car.Physics!.Anatomy.HasEngine);
        Assert.False(car.Physics.Anatomy.Drives);

        streets.Run(14f);

        Assert.True(car.Physics.Asleep, $"still moving at {car.Physics.Velocity.Length()} m/s");
        Assert.Null(car.Route);
        Assert.Contains(car, streets.Cars.All);
    }

    /// <summary>
    /// A car stood across the street, looking at a wall along the far kerb, five metres from
    /// its bumper. Its driver has no lane to follow there; all they can do is not drive into
    /// what they see. They turn away from the wall, come to lie along the street, and from
    /// there it is a lane again.
    /// </summary>
    [Fact]
    public void ACarOnItsOwnTurnsAwayFromAWallAndFindsBackIntoTraffic()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Photo photo = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        VoxelBody body = photo.Copies[car.Body];

        // A quarter turn to the left, thirty metres down the lane, with a wall along the far kerb
        var left = new Vector3(heading.Z, 0f, -heading.X);
        Vector3 at = car.Body.Position + heading * 30f;

        streets.AddBody(Streets.Wall(at + left * 7.75f, heading));
        Car copy = Stand(streets, body, at, left, heading);

        streets.Run(15f);

        Assert.True(streets.Crashes.Count == 0, string.Join("; ", streets.Crashes.Select(crash => $"a knock of {crash.Knock} m/s at {crash.At}")) + $" (the car is at {body.Position})");
        Assert.NotNull(copy.Route);
    }

    /// <summary>A photographed car, taken out of its picture and stood on the road by hand: nothing is cut away for it</summary>
    private static Car Stand(Streets streets, VoxelBody copy, Vector3 at, Vector3 facing, Vector3 heading)
    {
        // The copy looks along the heading of the car it was taken from; turn it from there
        float turn = MathF.Atan2(Vector3.Cross(heading, facing).Y, Vector3.Dot(heading, facing));
        Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn);

        copy.Orientation = Quaternion.Normalize(rotation * copy.Orientation);
        copy.Position = at;
        streets.AddBody(copy);
        streets.Cars.Placed(new Photograph.Placement(rotation, new List<VoxelBody> { copy }, new List<VoxelBody>()));

        Car car = streets.Cars.CarOf(copy)!;
        car.Physics!.Velocity = Vector3.Zero;
        Assert.True(Vector3.Dot(car.Physics.Forward, facing) > 0.999f);
        return car;
    }

    /// <summary>
    /// The same car with its bumper half a metre from the wall: no room to turn away. A driver
    /// backs out of that, turns, and drives on.
    /// </summary>
    [Fact]
    public void ACarWithItsNoseAgainstAWallBacksOutAndDrivesOn()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Photo photo = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        var left = new Vector3(heading.Z, 0f, -heading.X);
        Vector3 at = car.Body.Position + heading * 30f;

        streets.AddBody(Streets.Wall(at + left * (car.HalfLength + 0.5f + 0.75f), heading));
        Car copy = Stand(streets, photo.Copies[car.Body], at, left, heading);

        bool backed = false;
        bool away = streets.RunUntil(() => copy.Route != null, atMost: 30f, () => backed |= copy.Backing > 0f);

        Assert.True(backed, "it never backed out");
        Assert.True(away, $"it is still on its own at {copy.Body.Position}, given up {copy.GaveUp}");
    }

    /// <summary>
    /// Two cars stood nose to nose in a lane, two metres apart: too close for either to pull
    /// out. Each is in the other's way, and each would wait for the other to drive on. One that
    /// stands facing you will not: it is something to get round, and here to back away from first.
    /// </summary>
    [Fact]
    public void TwoCarsNoseToNoseDoNotWaitForEachOtherForEver()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Photo first = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        Photo second = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        Vector3 at = car.Body.Position + heading * 30f;

        Car one = Stand(streets, first.Copies[car.Body], at, heading, heading);
        Car other = Stand(streets, second.Copies[car.Body], at + heading * (2f * car.HalfLength + 2f), -heading, heading);
        int whole = one.Anatomy!.Voxels;

        Vector3 oneAt = one.Body.Position;
        Vector3 otherAt = other.Body.Position;

        bool apart = streets.RunUntil(
            () => Vector3.Distance(one.Body.Position, oneAt) > 12f && Vector3.Distance(other.Body.Position, otherAt) > 12f, atMost: 45f);

        Assert.True(apart, $"after 45 s one is {Vector3.Distance(one.Body.Position, oneAt)} m and the other {Vector3.Distance(other.Body.Position, otherAt)} m from where it stood");

        // And by driving, not by pushing: a driver whose car does not move with the engine pulling
        // backs out. Left to push, the two ground along each other until one came loose, at the cost of its paint.
        Assert.True(streets.Crashes.Count == 0, string.Join("; ", streets.Crashes.Select(crash => $"a knock of {crash.Knock} m/s at {crash.At}")));
        Assert.Equal(whole, one.Anatomy!.Voxels);
        Assert.Equal(whole, other.Anatomy!.Voxels);
    }

    [Fact]
    public void ACarThatIsWhollyInTheWayOfAPhotographIsGone()
    {
        (Streets streets, Car car, _) = OpenRoad();
        using Streets closing = streets;

        int before = streets.Cars.All.Count;
        CameraPose over = Behind(car, 12f);
        Place(streets, new Photo(new List<VoxelBody>(), new Dictionary<VoxelBody, VoxelBody>(), over, 0.3f, 22f), over);

        Assert.DoesNotContain(car, streets.Cars.All);
        Assert.DoesNotContain(car.Body, streets.Standing);
        Assert.Equal(before - 1, streets.Cars.All.Count);
        streets.NobodyLeftTraffic();

        // And the streets carry on without it
        streets.Run(3f);
        Assert.DoesNotContain(car, streets.Cars.All);
        streets.NobodyLeftTraffic();
    }

    // --- Cutting out ---

    /// <summary>Takes a photograph that cuts out what it shows, the way the game does</summary>
    private static (Photo Photo, Photograph.Hole Hole) CutOut(Streets streets, CameraPose from, float near, float depth)
    {
        Photo photo = Take(streets, from, near, depth);

        Photograph.Hole hole = Photograph.Hole.Carve(streets, FrustumVolume.FromPose(from, TanHalf, TanHalf, near, depth), PreciseReach);
        streets.Cars.CutOut(hole);

        return (photo, hole);
    }

    /// <summary>Puts back what a photograph cut out, the way the game does</summary>
    private static void PutBack(Streets streets, Photograph.Hole hole)
    {
        hole.Fill();
        streets.Cars.FilledIn(hole);
    }

    private static bool IsRoad(Streets streets, Vector3 at)
        => streets.World.GetBlock((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z)) != BlockRegistry.Air;

    /// <summary>
    /// A street with a car on it, cut out: the road is gone from the world and so is the car,
    /// and the picture has both. Put down where it was taken, the street is whole again, and
    /// the car on it drives on as if nothing had happened.
    /// </summary>
    [Fact]
    public void WhatAPhotographCutsOutIsGoneFromTheWorldAndInThePicture()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        var underTheCar = new Vector3(body.Position.X, Roads.Level - 0.5f, body.Position.Z);
        Assert.True(IsRoad(streets, underTheCar));

        CameraPose from = Behind(car, 12f);
        (Photo photo, Photograph.Hole hole) = CutOut(streets, from, near: 0.3f, depth: 22f);

        Assert.False(IsRoad(streets, underTheCar));
        Assert.True(photo.Pieces[0].IsSolidAt(underTheCar));
        Assert.True(hole.KeptBytes > 0);

        Assert.Contains(body, hole.Cut);
        Assert.True(body.IsEmpty);
        Assert.DoesNotContain(body, streets.Standing);
        Assert.Null(streets.Cars.CarOf(body));
        Assert.DoesNotContain(car, streets.Cars.All);

        Place(streets, photo, from);

        Car copy = streets.Cars.CarOf(photo.Copies[body])!;
        Assert.True(copy.Whole);
        Assert.Equal(car.Kind, copy.Kind);
        Assert.True(streets.RunUntil(() => copy.Route != null, atMost: 8f), $"not back in traffic after 8 s, at {copy.Body.Position}");

        Vector3 start = copy.Body.Position;
        streets.Run(4f);
        Assert.True(Vector3.Dot(copy.Body.Position - start, heading) > 15f);
        streets.NobodyLeftTraffic();
    }

    /// <summary>
    /// What was cut out is put back: not one block of the world differs from before, and the
    /// car that went with it stands where it stood, whole, at the speed it had, and is back in
    /// traffic within seconds. The picture stays as it is.
    /// </summary>
    [Fact]
    public void WhatWasCutOutCanBePutBack()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        WorldSnapshot world = WorldSnapshot.Of(streets.World);
        BodySnapshot whole = BodySnapshot.Of(body);
        float speed = car.Velocity.Length();

        (Photo photo, Photograph.Hole hole) = CutOut(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        List<BodySnapshot> pieces = photo.Pieces.Select(BodySnapshot.Of).ToList();
        Assert.True(world.Differing(streets.World) > 0);

        streets.Run(1f);
        PutBack(streets, hole);

        Assert.Equal(0, world.Differing(streets.World));
        Assert.Contains(body, streets.Standing);
        whole.AssertSame(body);
        Assert.Equal(whole.Position, body.Position);

        Car again = streets.Cars.CarOf(body)!;
        Assert.True(again.Whole);
        Assert.Equal(car.Kind, again.Kind);
        Assert.Single(streets.Cars.All, one => one.Body == body);
        Assert.True(MathF.Abs(again.Velocity.Length() - speed) < 0.01f, $"it had {speed} m/s and has {again.Velocity.Length()}");

        // The picture is untouched, and nothing of it is in the world
        for (int i = 0; i < photo.Pieces.Count; i++)
        {
            pieces[i].AssertSame(photo.Pieces[i]);
            Assert.DoesNotContain(photo.Pieces[i], streets.Standing);
        }

        Assert.True(streets.RunUntil(() => again.Route != null, atMost: 8f), $"not back in traffic after 8 s, at {body.Position}");

        Vector3 start = body.Position;
        streets.Run(4f);
        Assert.True(Vector3.Dot(body.Position - start, heading) > 15f);

        // It was put back, and cannot be put back a second time
        Assert.Throws<InvalidOperationException>(hole.Fill);
    }

    /// <summary>
    /// A frame through the middle of a car, from in front of it. The photograph takes the
    /// engine and the front wheels along, and what is left on the street has neither: it rolls
    /// on and comes to a stop. Put down, the front half drives off under its own power.
    /// </summary>
    [Fact]
    public void ACarCutInTwoIsHalfOnTheStreetAndHalfInThePicture()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        Vector3 at = body.Position;

        CameraPose over = CameraPose.FromLook(new Vector3(at.X, Roads.Level + 1f, at.Z) + heading * 12f, -heading, Vector3.UnitY);
        (Photo photo, _) = CutOut(streets, over, near: 0.3f, depth: 12f);

        Assert.Contains(car, streets.Cars.All);
        Assert.False(car.Whole);
        Assert.NotNull(car.Physics);
        Assert.False(car.Physics!.Anatomy.HasEngine);
        Assert.False(car.Physics.Anatomy.Drives);

        var right = new Vector3(-heading.Z, 0f, heading.X);
        Place(streets, photo, Moved(over, right * 40f), only: photo.Copies[body]);

        Car front = streets.Cars.CarOf(photo.Copies[body])!;
        Assert.False(front.Whole);
        Assert.True(front.Physics!.Anatomy.HasEngine);
        Assert.Equal(2, front.Physics.Anatomy.WholeWheels);
        Assert.True(front.Physics.Anatomy.Drives);
    }

    /// <summary>
    /// The street ahead of a car is cut out, a bridge carried off. The car does not drive on as
    /// if the road were still there: it stops at the edge, or goes over it and falls. Put back,
    /// the street carries traffic again.
    /// </summary>
    [Fact]
    public void NobodyDrivesOnOverAStreetThatWasCutOut()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Vector3 at = car.Body.Position;
        var eye = new Vector3(at.X, Roads.Level + 1f, at.Z);

        // From fourteen metres ahead of the car and on along the street: the frame reaches the road a few metres further on
        (_, Photograph.Hole hole) = CutOut(streets, CameraPose.FromLook(eye + heading * 14f, heading, Vector3.UnitY), near: 0.3f, depth: 25f);

        var inTheHole = new Vector3(at.X, Roads.Level - 0.5f, at.Z);
        Assert.True(IsRoad(streets, inTheHole + heading * 12f));
        Assert.False(IsRoad(streets, inTheHole + heading * 22f));
        Assert.Contains(car, streets.Cars.All);

        streets.Run(10f, () =>
        {
            float along = Vector3.Dot(car.Body.Position - at, heading);
            bool overTheHole = along > 20f && along < 34f;

            Assert.False(overTheHole && CarLab.WheelsAt(car.Body) > Roads.Level - 0.2f, $"a {car.Kind} is {along} m on, over the hole, as if the road were there");
        });

        PutBack(streets, hole);
        Assert.True(IsRoad(streets, inTheHole + heading * 22f));

        if (car.Route == null) return;

        // It had stopped at the edge: with the street back it drives on over where the hole was
        Assert.True(streets.RunUntil(() => Vector3.Dot(car.Body.Position - at, heading) > 40f || car.Route == null, atMost: 20f),
            $"still {Vector3.Dot(car.Body.Position - at, heading)} m on after 20 s");
        Assert.NotNull(car.Route);
    }

    // --- At the wheel ---

    /// <summary>
    /// The player drives a car, and a print put down cuts the front off it. They are still at
    /// its wheel, in what is left; and when the print is taken back the car is whole and still
    /// theirs to drive, not the city's.
    /// </summary>
    [Fact]
    public void TheCarThePlayerDrivesIsStillTheirsWhenAPhotographThatCutItIsTakenBack()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        Vector3 at = body.Position;
        streets.Cars.TakeTheWheel(car);

        CameraPose over = CameraPose.FromLook(new Vector3(at.X, Roads.Level + 1f, at.Z) + heading * 12f, -heading, Vector3.UnitY);
        Photograph.Placement placement = Place(streets, Nothing(over, 12f), over);

        Assert.False(car.Whole);
        Assert.Same(car, streets.Cars.Driven);

        streets.Run(1f);
        TakeBack(streets, placement);

        Car again = streets.Cars.CarOf(body)!;
        Assert.NotSame(car, again);
        Assert.Same(again, streets.Cars.Driven);
        Assert.True(again.Whole);
        Assert.True(again.Taken);

        streets.Cars.Controls = new CarControls(1f, 0f, false);
        streets.Run(4f);

        Assert.Null(again.Route);
        Assert.True(Vector3.Dot(body.Position - at, heading) > 20f);
        Assert.True(again.Velocity.Length() > 12f);
    }

    /// <summary>
    /// At the wheel the player's own car is not in their pictures: the camera is held out of
    /// it. A frame that takes the street from under the car and everything around it leaves
    /// the car itself as it is, in the picture and in the world, with the player at its wheel.
    /// </summary>
    [Fact]
    public void TheCarThePlayerSitsInIsLeftOutOfTheirOwnPictures()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        CameraPose behind = Behind(car, 12f);
        FrustumVolume frame = FrustumVolume.FromPose(behind, TanHalf, TanHalf, 0.3f, 22f);
        Assert.NotNull(body.CopyInside(frame, PreciseReach));

        streets.Cars.TakeTheWheel(car);
        BodySnapshot whole = BodySnapshot.Of(body);
        var underTheCar = new Vector3(body.Position.X, Roads.Level - 0.5f, body.Position.Z);

        Photograph.Hole hole = Photograph.Hole.Carve(streets, frame, PreciseReach, spared: body);
        streets.Cars.CutOut(hole);

        Assert.False(IsRoad(streets, underTheCar));
        Assert.DoesNotContain(body, hole.Cut);
        whole.AssertSame(body);
        Assert.Contains(body, streets.Standing);
        Assert.Same(car, streets.Cars.Driven);
        Assert.Null(car.Anatomy);

        // And a print put down through it takes nothing off it either
        PutBack(streets, hole);
        Photograph.Placement placement = Photograph.Placement.Put(streets, new List<VoxelBody>(), behind, behind, TanHalf, 0.3f, 22f, PreciseReach, spared: body);
        streets.Cars.Placed(placement);

        Assert.DoesNotContain(body, placement.Cut);
        whole.AssertSame(body);
        Assert.Same(car, streets.Cars.Driven);
    }

    /// <summary>
    /// A photograph cuts the player's car out from under them: nobody is at a wheel any more.
    /// Put back, the car is theirs still, and stands with the handbrake on instead of driving
    /// off with a driver of the city's.
    /// </summary>
    [Fact]
    public void ACarCutOutFromUnderThePlayerIsParkedWhenItIsPutBack()
    {
        (Streets streets, Car car, _) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        CameraPose behind = Behind(car, 12f);
        streets.Cars.TakeTheWheel(car);

        (_, Photograph.Hole hole) = CutOut(streets, behind, near: 0.3f, depth: 22f);
        Assert.Null(streets.Cars.Driven);
        Assert.Null(streets.Cars.CarOf(body));

        PutBack(streets, hole);

        Car again = streets.Cars.CarOf(body)!;
        Assert.Null(streets.Cars.Driven);
        Assert.True(again.Taken);

        Vector3 at = body.Position;
        streets.Run(10f);

        Assert.Null(again.Route);
        Assert.True(again.Physics!.Asleep);
        Assert.True(Vector3.Distance(at, body.Position) < 8f, $"it went {Vector3.Distance(at, body.Position)} m on with nobody in it");
    }

    // --- Dents ---

    /// <summary>A photographed car stood somewhere by hand and left there by the player: nobody drives it, the handbrake is on</summary>
    private static Car Parked(Streets streets, VoxelBody copy, Vector3 at, Vector3 heading)
    {
        Car car = Stand(streets, copy, at, heading, heading);
        streets.Cars.TakeTheWheel(car);
        streets.Cars.LeaveTheWheel();
        return car;
    }

    private static int Solid(VoxelBody body, Func<int, bool> alongTheCar)
    {
        int solid = 0;

        for (int y = 0; y < body.Size; y++)
        for (int z = 0; z < body.Size; z++)
        for (int x = 0; x < body.Size; x++)
            if (alongTheCar(x) && body.Get(x, y, z) != BlockRegistry.Air)
                solid++;

        return solid;
    }

    /// <summary>
    /// The player drives into the back of a car that stands in the lane. Both are dented, each
    /// where the other met it: the one in front at its tail, the one behind at its nose.
    /// </summary>
    [Fact]
    public void WhatACarRunsIntoIsDentedToo()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Photo photo = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        Car parked = Parked(streets, photo.Copies[car.Body], car.Body.Position + heading * 45f, heading);
        streets.Run(0.5f);

        int noseBefore = Solid(car.Body, x => x >= 20);
        int restBefore = Solid(car.Body, x => x < 20);
        int tailBefore = Solid(parked.Body, x => x < 12);
        int frontBefore = Solid(parked.Body, x => x >= 12);

        int debris = 0;
        streets.Cars.BrokeOff += (_, _, _) => debris++;

        streets.Cars.TakeTheWheel(car);
        streets.Cars.Controls = new CarControls(1f, 0f, false);

        float fastest = 0f;
        streets.Run(4f, () => fastest = MathF.Max(fastest, car.Velocity.Length()));

        Assert.True(fastest > 15f, $"it only got to {fastest} m/s");
        Assert.NotEmpty(streets.Crashes);

        Assert.True(Solid(car.Body, x => x >= 20) < noseBefore - 5, "the car that ran into the other kept its nose");
        Assert.Equal(restBefore, Solid(car.Body, x => x < 20));

        Assert.True(Solid(parked.Body, x => x < 12) < tailBefore - 5, "the car that was run into kept its tail");
        Assert.Equal(frontBefore, Solid(parked.Body, x => x >= 12));

        Assert.True(debris > 5);
        Assert.Contains(parked, streets.Cars.All);
        Assert.True(parked.Taken);
        Assert.NotNull(parked.Anatomy);
        Assert.Same(parked.Anatomy, parked.Physics!.Anatomy);
    }

    /// <summary>
    /// A car stands across the lane, and the player drives into its side at the pace of the
    /// traffic, right where its rear wheel is. Its side is dented; the wheel, flush with that
    /// side and the first thing to be met, is still a wheel.
    /// </summary>
    [Fact]
    public void ACarRunIntoAtItsWheelKeepsTheWheel()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Photo photo = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        var right = new Vector3(-heading.Z, 0f, heading.X);

        // Across the lane, with its rear axle on the line the player's car drives along
        Car parked = Stand(streets, photo.Copies[car.Body], car.Body.Position + heading * 22f + right * 1.4f, right, heading);
        streets.Cars.TakeTheWheel(parked);
        streets.Cars.LeaveTheWheel();
        streets.Run(0.3f);

        int Wheels() => Solid(parked.Body, _ => true) - Bodywork();
        int Bodywork()
        {
            int solid = 0;
            for (int y = 0; y < parked.Body.Size; y++)
            for (int z = 0; z < parked.Body.Size; z++)
            for (int x = 0; x < parked.Body.Size; x++)
            {
                int block = parked.Body.Get(x, y, z);
                if (block != BlockRegistry.Air && !CarLab.Materials.IsWheel(block)) solid++;
            }

            return solid;
        }

        int wheels = Wheels();
        int bodywork = Bodywork();

        streets.Cars.TakeTheWheel(car);
        streets.Cars.Controls = new CarControls(1f, 0f, false);
        streets.Run(2.5f);

        Assert.NotEmpty(streets.Crashes);
        Assert.True(Bodywork() < bodywork - 5, $"the car that was run into lost {bodywork - Bodywork()} voxels of its side");
        Assert.Equal(wheels, Wheels());
        Assert.Equal(4, parked.Physics!.Anatomy.WholeWheels);
    }

    /// <summary>
    /// A car comes down on its wheels. From a jump off a ramp they take it and nothing breaks;
    /// from the height of a house they are gone, and what is left stands on its floor.
    /// </summary>
    [Theory]
    [InlineData(2.5f, false)]
    [InlineData(25f, true)]
    public void WheelsTakeALandingButNotAFallFromAHouse(float metres, bool breaks)
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        Photo photo = Take(streets, Behind(car, 12f), near: 0.3f, depth: 22f);
        var right = new Vector3(-heading.Z, 0f, heading.X);
        Car dropped = Parked(streets, photo.Copies[car.Body], car.Body.Position + heading * 30f + Vector3.UnitY * metres, heading);
        int whole = dropped.Body.CountSolid();

        int Bodywork()
        {
            int solid = 0;
            for (int y = 0; y < dropped.Body.Size; y++)
            for (int z = 0; z < dropped.Body.Size; z++)
            for (int x = 0; x < dropped.Body.Size; x++)
            {
                int block = dropped.Body.Get(x, y, z);
                if (block != BlockRegistry.Air && !CarLab.Materials.IsWheel(block)) solid++;
            }

            return solid;
        }

        int bodywork = Bodywork();
        streets.Run(5f);

        Assert.Contains(dropped, streets.Cars.All);
        Assert.True(dropped.Physics!.Up.Y > 0.9f, "it did not land on its wheels");

        if (breaks)
        {
            Assert.True(dropped.Physics.Anatomy.WholeWheels < 4, $"all four wheels took a fall of {metres} m");
            Assert.True(dropped.Body.CountSolid() < whole);

            // It came down on its wheels, and they are what it lost: nothing else of it met the ground that hard
            Assert.Equal(bodywork, Bodywork());
        }
        else
        {
            Assert.Equal(whole, dropped.Body.CountSolid());
            Assert.Equal(4, dropped.Physics.Anatomy.WholeWheels);
        }
    }

    // --- Taking a photograph back ---

    private static Photo Nothing(CameraPose from, float depth) => new(new List<VoxelBody>(), new Dictionary<VoxelBody, VoxelBody>(), from, 0.3f, depth);

    /// <summary>
    /// A street with a car on it, photographed and put down thirty metres on at a slant, into
    /// the road, the kerb and the houses. Taken back seconds later, nothing shows that it ever
    /// lay there: not one block of the world differs, and the pieces are out of the world and
    /// where they were photographed.
    /// </summary>
    [Fact]
    public void APhotographTakenBackLeavesThePlaceAsItWas()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        WorldSnapshot world = WorldSnapshot.Of(streets.World);

        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 22f);
        List<BodySnapshot> pieces = photo.Pieces.Select(BodySnapshot.Of).ToList();
        Assert.True(pieces.Count >= 2);

        var right = new Vector3(-heading.Z, 0f, heading.X);
        CameraPose to = CameraPose.FromLook(from.Position + heading * 30f + Vector3.UnitY * 1.3f, heading + right * 0.45f - Vector3.UnitY * 0.3f, Vector3.UnitY, roll: 0.2f);

        Photograph.Placement placement = Place(streets, photo, to);
        Assert.True(world.Differing(streets.World) > 0);
        Assert.True(placement.KeptBytes > 0);
        Assert.All(photo.Pieces, piece => Assert.Contains(piece, streets.Standing));

        streets.Run(3f);
        TakeBack(streets, placement);

        Assert.Equal(0, world.Differing(streets.World));

        for (int i = 0; i < photo.Pieces.Count; i++)
        {
            VoxelBody piece = photo.Pieces[i];

            Assert.DoesNotContain(piece, streets.Standing);
            Assert.Null(streets.Cars.CarOf(piece));
            Assert.Equal(pieces[i].Position, piece.Position);
            Assert.Equal(pieces[i].Orientation, piece.Orientation);
            pieces[i].AssertSame(piece);
        }

        // It was taken back, not put away: it cannot be taken back a second time
        Assert.Throws<InvalidOperationException>(placement.TakeBack);
    }

    /// <summary>
    /// A second photograph put down across the first: it cuts into the first one's pieces and
    /// into the world around them. Taken back, the first one's pieces are whole again, voxel
    /// for voxel and with every cut face they had, and stand where they stood.
    /// </summary>
    [Fact]
    public void TakenBackAPhotographGivesBackWhatItCutOutOfAnEarlierOne()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        CameraPose from = Behind(car, 12f);
        Photo first = Take(streets, from, near: 0.3f, depth: 22f);
        VoxelBody street = first.Pieces[0];

        var right = new Vector3(-heading.Z, 0f, heading.X);
        CameraPose to = CameraPose.FromLook(from.Position + heading * 30f + Vector3.UnitY * 0.8f, heading + right * 0.2f, Vector3.UnitY, roll: -0.3f);
        Place(streets, first, to, only: street);

        WorldSnapshot world = WorldSnapshot.Of(streets.World);
        BodySnapshot piece = BodySnapshot.Of(street);
        Assert.True(street.RefinementCount > 0);

        // A picture of nothing, put down from the side through the piece and the road under it
        Vector3 beside = street.Position - right * 14f + Vector3.UnitY * 3f;
        CameraPose across = CameraPose.FromLook(beside, street.Position - Vector3.UnitY * 2f - beside, Vector3.UnitY);
        Photograph.Placement second = Place(streets, Nothing(across, 30f), across);

        Assert.Contains(street, second.Cut);
        Assert.True(world.Differing(streets.World) > 0);

        TakeBack(streets, second);

        piece.AssertSame(street);
        Assert.Equal(piece.Position, street.Position);
        Assert.Contains(street, streets.Standing);
        Assert.Equal(0, world.Differing(streets.World));
    }

    /// <summary>
    /// The engine and the front wheels of a car are cut away, and the road ahead of it. What is
    /// left rolls on and stops. Taken back, the car is whole, stands where it was cut, and is
    /// back in traffic within seconds, on a road that is there again.
    /// </summary>
    [Fact]
    public void ACarAPhotographCutIntoIsWholeAgainWhenItIsTakenBack()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        Vector3 at = body.Position;
        BodySnapshot whole = BodySnapshot.Of(body);
        float speed = car.Velocity.Length();
        Assert.True(speed > 4f);

        CameraPose over = CameraPose.FromLook(new Vector3(at.X, Roads.Level + 1f, at.Z) + heading * 12f, -heading, Vector3.UnitY);
        Photograph.Placement placement = Place(streets, Nothing(over, 12f), over);

        Assert.False(car.Whole);
        streets.Run(2f);
        Assert.True(Vector3.Distance(body.Position, at) > 1f);

        TakeBack(streets, placement);

        Car again = streets.Cars.CarOf(body)!;
        whole.AssertSame(body);
        Assert.True(again.Whole);
        Assert.Null(again.Anatomy);
        Assert.False(again.Placed);
        Assert.Equal(at, body.Position);
        Assert.Equal(whole.Orientation, body.Orientation);
        Assert.True(MathF.Abs(again.Velocity.Length() - speed) < 0.01f, $"it had {speed} m/s and has {again.Velocity.Length()}");
        Assert.DoesNotContain(car, streets.Cars.All);

        Assert.True(streets.RunUntil(() => again.Route != null, atMost: 8f), $"not back in traffic after 8 s, at {body.Position}");

        Vector3 from = body.Position;
        streets.Run(4f);
        Assert.True(Vector3.Dot(body.Position - from, heading) > 15f);
        Assert.NotNull(again.Route);
    }

    /// <summary>A car that was wholly inside the frame is gone; taken back, the photograph gives it back to the street</summary>
    [Fact]
    public void ACarAPhotographLeftNothingOfIsBackWhenItIsTakenBack()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        BodySnapshot whole = BodySnapshot.Of(body);

        CameraPose over = Behind(car, 12f);
        Photograph.Placement placement = Place(streets, Nothing(over, 22f), over);
        Assert.DoesNotContain(body, streets.Standing);
        Assert.True(body.IsEmpty);

        streets.Run(1f);
        TakeBack(streets, placement);

        Assert.Contains(body, streets.Standing);
        whole.AssertSame(body);
        Assert.Equal(whole.Position, body.Position);

        Car again = streets.Cars.CarOf(body)!;
        Assert.True(again.Whole);
        Assert.Equal(car.Kind, again.Kind);
        Assert.Single(streets.Cars.All, one => one.Body == body);

        Assert.True(streets.RunUntil(() => again.Route != null, atMost: 8f), $"not back in traffic after 8 s, at {body.Position}");

        Vector3 from = body.Position;
        streets.Run(4f);
        Assert.True(Vector3.Dot(body.Position - from, heading) > 15f);
    }

    /// <summary>
    /// A photograph that takes a car off the street, left lying for a few seconds and taken
    /// back, again and again. Each time the streets fill the gap, and each time the car comes
    /// back. The city does not fill up with cars for it: for the one that comes back, one goes
    /// that nobody is looking at.
    /// </summary>
    [Fact]
    public void PuttingDownAndTakingBackOverAndOverDoesNotFillTheStreetsWithCars()
    {
        (Streets streets, Car car, _) = OpenRoad();
        using Streets closing = streets;

        VoxelBody body = car.Body;
        int cars = streets.Cars.All.Count;

        for (int round = 0; round < 6; round++)
        {
            Car now = streets.Cars.CarOf(body)!;
            Vector3 heading = Streets.Heading(now);
            Vector3 at = body.Position;

            CameraPose over = CameraPose.FromLook(new Vector3(at.X, Roads.Level + 1f, at.Z) - heading * 12f, heading, Vector3.UnitY);
            Photograph.Placement placement = Place(streets, Nothing(over, 22f), over);
            Assert.Null(streets.Cars.CarOf(body));

            // Long enough for the streets to have another car appear in its stead
            streets.Run(2f);
            Assert.Equal(cars, streets.Cars.All.Count);

            TakeBack(streets, placement);
            Assert.NotNull(streets.Cars.CarOf(body));
            Assert.Equal(cars, streets.Cars.All.Count);

            streets.Run(0.5f);
        }
    }

    /// <summary>
    /// The car in a photograph drives off when the photograph is put down. Taken back, the car
    /// is in the picture again, not on the street; and put down a second time, it drives off
    /// once more with the speed the picture caught it at.
    /// </summary>
    [Fact]
    public void TheCarOfAPhotographTakenBackIsInThePictureAgain()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        CameraPose from = Behind(car, 12f);
        Photo photo = Take(streets, from, near: 0.3f, depth: 22f);
        VoxelBody body = photo.Copies[car.Body];
        BodySnapshot pictured = BodySnapshot.Of(body);
        float speed = car.Velocity.Length();

        Photograph.Placement placement = Place(streets, photo, Moved(from, heading * 30f));
        Assert.NotNull(streets.Cars.CarOf(body));

        streets.Run(3f);
        Assert.True(Vector3.Distance(body.Position, pictured.Position + heading * 30f) > 8f);

        TakeBack(streets, placement);

        Assert.Null(streets.Cars.CarOf(body));
        Assert.DoesNotContain(body, streets.Standing);
        Assert.Equal(pictured.Position, body.Position);
        Assert.Equal(pictured.Orientation, body.Orientation);
        Assert.DoesNotContain(streets.Cars.All, one => one.Body == body);

        Place(streets, photo, Moved(from, heading * 31f));

        Car copy = streets.Cars.CarOf(body)!;
        Assert.True(Vector3.Distance(body.Position, pictured.Position + heading * 31f) < 0.001f);
        Assert.True(Vector3.Distance(copy.Velocity, heading * speed) < 0.01f);
    }

    /// <summary>
    /// Moving a photograph that lies in the world is taking it back and putting it down a block
    /// over. Afterwards the world is the one in which it was put there in the first place: the
    /// first try has left no trace.
    /// </summary>
    [Fact]
    public void APhotographPutDownAgainABlockOverLeavesNoTraceOfTheFirstTry()
    {
        WorldSnapshot Put(bool twice)
        {
            (Streets streets, Car car, Vector3 heading) = OpenRoad();
            using Streets closing = streets;

            CameraPose from = Behind(car, 12f);
            Photo photo = Take(streets, from, near: 0.3f, depth: 22f);

            var right = new Vector3(-heading.Z, 0f, heading.X);
            CameraPose to = CameraPose.FromLook(from.Position + heading * 30f + Vector3.UnitY * 1.3f, heading + right * 0.45f - Vector3.UnitY * 0.3f, Vector3.UnitY);

            if (twice) TakeBack(streets, Place(streets, photo, to));
            Place(streets, photo, Moved(to, right + Vector3.UnitY));

            return WorldSnapshot.Of(streets.World);
        }

        WorldSnapshot once = Put(twice: false);

        (Streets streets, _, _) = OpenRoad();
        using Streets untouched = streets;
        Assert.True(once.Differing(streets.World) > 0, "the photograph cut nothing away: this test would test nothing");

        // The same world, but for the detour: compared through a world that holds the second state
        WorldSnapshot detour = Put(twice: true);
        Assert.Equal(once.Chunks.Count(), detour.Chunks.Count());
        Assert.True(Same(once, detour));
    }

    private static bool Same(WorldSnapshot one, WorldSnapshot other) => one.SameAs(other);

    [Fact]
    public void PiecesStoodByHandCannotBeTakenBack()
    {
        var placement = new Photograph.Placement(Quaternion.Identity, new List<VoxelBody>(), new List<VoxelBody>());

        Assert.Throws<InvalidOperationException>(placement.TakeBack);
    }
}
