using System.Numerics;
using System.Runtime.CompilerServices;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The cars of the city. Around the player there is traffic: cars keep to their lanes, keep
/// their distance, wait their turn at crossings and stop for whatever stands in the road,
/// the player included. Traffic drives on rails, which is cheap and never goes wrong; but the
/// moment the road is gone from under a car, something is cut off it or it is run into, it is
/// handed to <see cref="CarPhysics"/> and falls, rolls and crashes by what it is made of.
///
/// A photographed car is a copy of its voxels and of how fast it was going. Put down, it goes
/// on from there: it drives if the photograph took its engine and wheels along, it rolls if
/// there are only wheels, and it lies where it lands otherwise. A whole car that finds itself
/// on a street steers into the lane and is traffic again.
///
/// The player can get into any of them and drive it. Such a car is theirs from then on and
/// stays where they leave it. And whatever hits something hard is dented by it, the player's
/// car and the city's alike.
/// </summary>
internal sealed partial class Cars
{
    /// <summary>Metres around the player in which there is traffic, and beyond which a car is let go</summary>
    private const float TrafficRadius = 280f;
    private const float KeepBeyond = 50f;

    /// <summary>However much lane there is in reach, never more cars than this</summary>
    private const int MostCars = 150;

    /// <summary>No car appears closer than this, and none closer than the second distance where the player is looking</summary>
    private const float NearestSpawn = 45f;
    private const float NearestSeenSpawn = 170f;

    /// <summary>
    /// Cars that appear in the frame the player arrives somewhere, in each frame after it while
    /// the streets there fill, and in a frame of ordinary driving. Building and meshing a car
    /// takes most of a millisecond: all hundred and fifty at once were an eighth of a second in
    /// which nothing moved. The frame of the arrival is a cut anyway and takes the nearest ones.
    /// </summary>
    internal const int AppearOnArrival = 24;
    internal const int AppearWhileFilling = 4;
    private const int AppearDriving = 2;

    /// <summary>Seconds after which streets that have not filled are left as full as they got</summary>
    private const float FillAtMost = 3f;

    private const float Acceleration = 2.6f;
    private const float Braking = 3.5f;
    private const float HardBraking = 9f;

    /// <summary>Metres a standing car keeps to what is in front of it</summary>
    private const float StandingGap = 2.2f;

    /// <summary>Metres before the line at which a car asks the crossing to be let in</summary>
    private const float AskWithin = 16f;

    private const float RightBendSpeed = 4.2f;
    private const float LeftBendSpeed = 5.5f;
    private const float TurnRoundSpeed = 2.5f;

    /// <summary>Looking ahead: this many spots, this far apart, from just in front of the bumper</summary>
    private const int LookSpots = 16;
    private const float LookStep = 1.6f;
    private const float LookFrom = 0.4f;

    /// <summary>Every car looks ahead once in this many frames; in between it reckons with what it saw</summary>
    private const int LookEvery = 3;

    /// <summary>Metres per second a car on its own drives at</summary>
    private const float FreeSpeed = 8f;

    private const float GiveUpAfter = 2.5f;

    /// <summary>Seconds after which the driver of a car that got nowhere tries once more</summary>
    private const float TryAgainAfter = 20f;

    /// <summary>
    /// Metres of missing road a tyre rolls over without noticing. Where a piece of street was
    /// put down, a gap a finger wide runs along its edge, and a driver who took that for a hole
    /// would stand on the brake at every seam.
    /// </summary>
    private const float TyreSpan = 0.3f;

    /// <summary>
    /// A car of the traffic that has stood this long, in a jam nobody is looking at or given up
    /// after a crash, is taken away. Nothing a photograph put down or cut into ever is.
    /// </summary>
    private const float TowAfter = 30f;

    private static readonly (CarKind Kind, int Weight)[] Fleet =
    {
        (CarKind.Sedan, 30), (CarKind.Hatchback, 20), (CarKind.Pickup, 16), (CarKind.Van, 14), (CarKind.Coupe, 12), (CarKind.Taxi, 8),
    };

    private readonly IBodyHost _host;
    private readonly CarMaterials _materials;
    private readonly Random _random;
    private readonly CarSpace _space;
    private readonly RightOfWay _rightOfWay = new();

    private readonly List<Car> _cars = new();
    private readonly Dictionary<VoxelBody, Car> _byBody = new();
    private readonly Dictionary<CarKind, CarAnatomy> _whole = new();
    private readonly ConditionalWeakTable<VoxelBody, Frozen> _frozen = new();

    /// <summary>A street in reach: where it leads from, how far its middle is from the player, and the metres of lane it has</summary>
    private readonly record struct Street(Crossing From, Heading Heading, float Distance, float Metres);

    /// <summary>The streets in reach, and which of them are the nearest, in that order</summary>
    private readonly List<Street> _streets = new();
    private readonly List<int> _nearest = new();
    private Vector2 _surveyedAt = new(float.MaxValue);
    private float _surveyedWhen = float.MinValue;
    private int _wanted;
    private float _laneMetresPerCar = float.MaxValue;
    private float _reach = TrafficRadius;

    /// <summary>
    /// The player has just arrived and the streets are still getting their cars, from the
    /// nearest street outwards: for how long already, and how many of the nearest streets are
    /// open to new cars by now
    /// </summary>
    private bool _filling;
    private float _fillingFor;
    private int _open;

    private float _time;
    private int _frame;
    private Vector3? _lastPlayer;
    private Vector3 _player;
    private Vector3 _eye;
    private Vector3 _looking;

    /// <summary>A photographed car as the photograph holds it: what it was and how it moved</summary>
    private sealed record Frozen(Vector3 Velocity, CarKind Kind, bool Whole, int Voxels);

    /// <summary>A car as it was the moment a photograph cut into it, for when that photograph is taken back</summary>
    private sealed record Uncut(VoxelBody Body, CarKind Kind, bool Whole, CarAnatomy? Anatomy, bool Placed, bool Taken,
        Vector3 Velocity, Vector3 Position, Quaternion Orientation, float Spin);

    /// <summary>
    /// What cut into cars last, a print put down or a photograph that cut out what it shows,
    /// and those cars as they were before: when it is undone, they are whole again
    /// </summary>
    private object? _lastCutter;
    private readonly List<Uncut> _uncut = new();

    /// <summary>Metres per second squared things fall with: the scene's own</summary>
    public float Gravity { get; set; } = 18f;

    /// <summary>How busy the streets are: one car for every so many metres of lane in reach</summary>
    public float LaneMetresPerCar { get; set; } = 70f;

    /// <summary>A car hit something hard: where, and the change of speed in metres per second</summary>
    public event Action<Vector3, float>? Crashed;

    /// <summary>A car dropped out of traffic and is on its own from here on, with what it was that made it</summary>
    public event Action<Car, string>? LeftTraffic;

    public IReadOnlyList<Car> All => _cars;
    public int InTraffic { get; private set; }

    /// <summary>The car the player is at the wheel of, if any</summary>
    public Car? Driven { get; private set; }

    /// <summary>What the player does at that wheel; set it before each <see cref="Update"/></summary>
    public CarControls Controls { get; set; }

    public Cars(IBodyHost host, CityMaterials city, CarMaterials materials, Random random)
    {
        _host = host;
        _materials = materials;
        _random = random;
        _space = new CarSpace(host.World, city, body => _byBody.TryGetValue(body, out Car? car) ? car.Velocity : Vector3.Zero);

        foreach (CarKind kind in Enum.GetValues<CarKind>())
            _whole[kind] = CarAnatomy.Of(CarModel.Build(kind, materials.Paints[0], materials), materials)!;
    }

    public Car? CarOf(VoxelBody body) => _byBody.GetValueOrDefault(body);

    /// <summary>
    /// The player gets into a car and drives it themself from here on. A car of the traffic
    /// leaves its lane for that, at the speed it had; what its own driver was up to is forgotten.
    /// </summary>
    public void TakeTheWheel(Car car)
    {
        if (car.Route != null) Release(car, "the player took the wheel");

        car.Taken = true;
        car.GaveUp = false;
        car.Holding = false;
        car.Stuck = 0f;
        car.Backing = 0f;
        car.Physics!.Wake();

        Driven = car;
        Controls = CarControls.None;
    }

    /// <summary>The player gets out. The car stays where it is, theirs, with the handbrake on.</summary>
    public void LeaveTheWheel()
    {
        Driven = null;
        Controls = CarControls.None;
    }

    private CarAnatomy AnatomyOf(Car car) => car.Anatomy ?? _whole[car.Kind];

    /// <summary>One frame of all cars. <paramref name="eye"/> and <paramref name="looking"/> are the camera's, so that no car appears in plain sight.</summary>
    public void Update(float dt, Vector3 player, Vector3 eye, Vector3 looking)
    {
        _time += dt;
        _frame++;

        // Arrived somewhere new, by travelling or by starting the game: the streets fill from scratch
        bool arrived = _lastPlayer is not { } last || Vector3.Distance(last, player) > 120f;
        _lastPlayer = _player = player;
        _eye = eye;
        _looking = looking;

        _space.Refresh(_host.Bodies);
        Populate(arrived, dt);
        _rightOfWay.Decide();

        int traffic = 0;
        for (int i = _cars.Count - 1; i >= 0; i--)
        {
            Car car = _cars[i];

            if (car.Route != null) DriveInTraffic(car, dt, (i + _frame) % LookEvery == 0);
            else DriveFree(car, dt, (i + _frame) % LookEvery == 0);

            if (car.Route != null) traffic++;
        }

        InTraffic = traffic;
    }

    // --- Photographs ---

    /// <summary>A photograph copied a body: if it is a car, the copy remembers what it was and how it moved</summary>
    public void Photographed(VoxelBody source, VoxelBody copy)
    {
        if (!_byBody.TryGetValue(source, out Car? car)) return;

        _frozen.AddOrUpdate(copy, new Frozen(car.Velocity, car.Kind, car.Whole, AnatomyOf(car).Voxels));
    }

    /// <summary>
    /// A photograph was put down. Cars it cut into are what is left of them from here on; the
    /// cars in the photograph go on with the speed they had, turned the way the picture was
    /// turned; and everything that had come to rest looks again at what it rests on.
    /// </summary>
    public void Placed(Photograph.Placement placement)
    {
        CutInto(placement.Cut, placement);

        foreach (VoxelBody piece in placement.Pieces)
        {
            if (!_frozen.TryGetValue(piece, out Frozen? frozen)) continue;
            if (CarAnatomy.Of(piece, _materials) is not { } anatomy) continue;

            var car = new Car
            {
                Body = piece,
                Kind = frozen.Kind,
                Whole = frozen.Whole && anatomy.Voxels == frozen.Voxels,
                Anatomy = anatomy,
                Placed = true,
            };

            car.Physics = new CarPhysics(piece, anatomy, Vector3.Transform(frozen.Velocity, placement.Rotation)) { Powered = true };
            _cars.Add(car);
            _byBody[piece] = car;
        }

        LookAgain();
    }

    /// <summary>
    /// A photograph cut out what it shows. A car it took whole is gone from the street: it is
    /// in the picture now. Cars it cut into are what is left of them from here on, and
    /// everything that had come to rest looks again at what it rests on.
    /// </summary>
    public void CutOut(Photograph.Hole hole)
    {
        CutInto(hole.Cut, hole);
        LookAgain();
    }

    /// <summary>
    /// Something cut into these bodies. Those of them that are cars go on as what is left of
    /// them, or are gone if nothing is; how they were is kept for <see cref="MakeWhole"/>.
    /// </summary>
    private void CutInto(IReadOnlyList<VoxelBody> cut, object cutter)
    {
        _lastCutter = cutter;
        _uncut.Clear();

        foreach (VoxelBody body in cut)
        {
            if (!_byBody.TryGetValue(body, out Car? car)) continue;

            CarAnatomy? left = CarAnatomy.Of(body, _materials);

            // The frame went through the car's grid but took nothing that counts
            if (left != null && left.Voxels == AnatomyOf(car).Voxels) continue;

            _uncut.Add(new Uncut(body, car.Kind, car.Whole, car.Anatomy, car.Placed, car.Taken, car.Velocity, body.Position, body.Orientation, body.Spin));

            if (left == null)
            {
                Remove(car);
                continue;
            }

            car.Whole = false;
            car.Anatomy = left;

            if (car.Route != null) Release(car, "a photograph cut into it");
            else car.Physics!.Recut(body, left);
        }
    }

    /// <summary>
    /// A photograph was taken back. The cars it had put down are in the picture again. The cars
    /// it had cut into are whole, and they are where they were cut, moving as they moved: a
    /// whole one finds back into traffic from there. Call it once the photograph has given the
    /// bodies back what it took.
    /// </summary>
    public void TakenBack(Photograph.Placement placement)
    {
        foreach (VoxelBody piece in placement.Pieces)
            if (_byBody.TryGetValue(piece, out Car? put))
                Forget(put);

        MakeWhole(placement);
        LookAgain();
    }

    /// <summary>
    /// The hole a photograph cut out was filled again: the cars it had cut into or taken are
    /// back as they were, where they were, moving as they moved. Call it once the hole has
    /// given the bodies back what it took.
    /// </summary>
    public void FilledIn(Photograph.Hole hole)
    {
        MakeWhole(hole);
        LookAgain();
    }

    /// <summary>The cars that <paramref name="cutter"/> cut into are what they were before, if nothing else has cut into cars since</summary>
    private void MakeWhole(object cutter)
    {
        if (cutter != _lastCutter) return;

        int whole = 0;

        foreach (Uncut was in _uncut)
        {
            // What is left of it may have the player at the wheel, or have had since it was cut.
            // It goes back to where it was cut all the same: what was cut away is back there
            // too, and where the rest has got to since may be in the middle of it.
            bool driven = false;
            bool taken = was.Taken;

            if (_byBody.TryGetValue(was.Body, out Car? left))
            {
                driven = left == Driven;
                taken |= left.Taken;
                Forget(left);
            }

            if (was.Whole) whole++;

            (was.Body.Position, was.Body.Orientation, was.Body.Spin) = (was.Position, was.Orientation, was.Spin);

            var car = new Car
            {
                Body = was.Body,
                Kind = was.Kind,
                Whole = was.Whole,
                Anatomy = was.Anatomy,
                Placed = was.Placed,
                Taken = taken,
            };

            car.Physics = new CarPhysics(was.Body, AnatomyOf(car), was.Velocity) { Powered = true };
            _cars.Add(car);
            _byBody[was.Body] = car;
            if (driven) Driven = car;
        }

        _uncut.Clear();
        _lastCutter = null;
        MakeRoomFor(whole);
    }

    /// <summary>
    /// Whole cars are back that the streets have replaced since they went. For each one too
    /// many, a car of the traffic goes that nobody is looking at; otherwise putting a
    /// photograph down and taking it back, over and over, would fill the city with cars.
    /// </summary>
    private void MakeRoomFor(int back)
    {
        int traffic = 0;
        foreach (Car car in _cars)
            if (car.Route != null)
                traffic++;

        int tooMany = Math.Min(back, traffic + back - _wanted);

        for (int i = _cars.Count - 1; i >= 0 && tooMany > 0; i--)
        {
            Car car = _cars[i];
            if (car.Route == null || car.Placed || Seen(car.Body.Position)) continue;

            Remove(car);
            tooMany--;
        }
    }

    /// <summary>The world changed: everything that had come to rest looks again at what it rests on</summary>
    private void LookAgain()
    {
        foreach (Car car in _cars)
        {
            if (car.Physics == null) continue;

            car.Physics.Wake();
            car.GaveUp = false;
            car.Stuck = 0f;
            car.BackedOut = 0;
        }
    }

    // --- Traffic ---

    private void Populate(bool arrived, float dt)
    {
        var at = new Vector2(_player.X, _player.Z);
        if (arrived || _time - _surveyedWhen > 1f || Vector2.Distance(at, _surveyedAt) > 40f) Survey(at);

        if (arrived)
        {
            LetGoOfTheTrafficLeftBehind();
            _filling = true;
            _fillingFor = 0f;
            _open = 0;
        }

        int traffic = 0;
        foreach (Car car in _cars)
            if (car.Route != null)
                traffic++;

        // On arriving the streets fill within half a second, the nearest first, so that what
        // pops up late is far away and small. After that a car or two a frame, out of sight, as
        // the world loads further out and cars drive off.
        _fillingFor += dt;
        if (traffic >= _wanted || _fillingFor > FillAtMost) _filling = false;

        int appearing = arrived ? AppearOnArrival : _filling ? AppearWhileFilling : AppearDriving;
        int tries = _filling ? 40 * appearing : 6;

        // As many of the nearest streets as it takes for the cars that are due, and one more
        // each frame at least: a street that has no room for its share must not hold up the rest
        if (_filling) _open = Math.Min(_streets.Count, Math.Max(_open + 1, StreetsThatTake(traffic + appearing)));
        int among = _filling ? _open : _streets.Count;

        while (traffic < _wanted && appearing > 0 && tries-- > 0)
        {
            if (!TrySpawn(_filling, among)) continue;

            traffic++;
            appearing--;
        }
    }

    /// <summary>
    /// The player is somewhere else all of a sudden. The traffic of where they were is out of
    /// reach and is let go now, before the cars for the streets here are counted: left to the
    /// end of the frame, it would stand in for them, and the streets here would stay empty.
    /// </summary>
    private void LetGoOfTheTrafficLeftBehind()
    {
        for (int i = _cars.Count - 1; i >= 0; i--)
        {
            Car car = _cars[i];
            if (car.Route != null && Vector3.Distance(car.Body.Position, _player) > _reach + KeepBeyond) Remove(car);
        }

        _space.Refresh(_host.Bodies);
    }

    /// <summary>How many of the nearest streets it takes to hold that many cars</summary>
    private int StreetsThatTake(int cars)
    {
        float metres = 0f;

        for (int i = 0; i < _nearest.Count; i++)
        {
            metres += _streets[_nearest[i]].Metres;
            if (metres >= cars * _laneMetresPerCar) return i + 1;
        }

        return _nearest.Count;
    }

    /// <summary>Which streets are in reach of the player, and how many cars that much lane takes</summary>
    private void Survey(Vector2 around)
    {
        _surveyedAt = around;
        _surveyedWhen = _time;
        _streets.Clear();

        // Never out to where the world is not loaded: there is no road there to drive on
        float radius = _reach = MathF.Min(TrafficRadius, (_host.World.LoadRadius - 2) * Chunk.Size);
        float metres = 0f;

        int firstX = (int)MathF.Floor((around.X - radius - CityGrid.LineX(0)) / CityGrid.PitchX);
        int lastX = (int)MathF.Ceiling((around.X + radius - CityGrid.LineX(0)) / CityGrid.PitchX);
        int firstZ = (int)MathF.Floor((around.Y - radius - CityGrid.LineZ(0)) / CityGrid.PitchZ);
        int lastZ = (int)MathF.Ceiling((around.Y + radius - CityGrid.LineZ(0)) / CityGrid.PitchZ);

        for (int z = firstZ; z <= lastZ; z++)
        for (int x = firstX; x <= lastX; x++)
        {
            var crossing = new Crossing(x, z);

            foreach (Heading heading in stackalloc[] { Heading.North, Heading.East, Heading.South, Heading.West })
            {
                if (!Roads.IsOpen(crossing, heading)) continue;

                Vector2 middle = (crossing.Centre + crossing.Towards(heading).Centre) * 0.5f;
                float distance = Vector2.Distance(middle, around);
                if (distance > radius) continue;

                float lane = Vector2.Distance(crossing.Centre, crossing.Towards(heading).Centre) * Roads.LaneCount(crossing, heading);
                _streets.Add(new Street(crossing, heading, distance, lane));
                metres += lane;
            }
        }

        _nearest.Clear();
        for (int i = 0; i < _streets.Count; i++) _nearest.Add(i);
        _nearest.Sort((a, b) => _streets[a].Distance.CompareTo(_streets[b].Distance));

        _wanted = Math.Min(MostCars, (int)(metres / LaneMetresPerCar));

        // Where there is more lane in reach than cars to go round, they are spread thinner, not kept near
        _laneMetresPerCar = _wanted > 0 ? metres / _wanted : float.MaxValue;
    }

    /// <summary>
    /// Tries a random spot on one of the nearest <paramref name="among"/> streets for a new car.
    /// While the streets fill after an arrival, cars appear nearer and in plain sight too: the
    /// whole view is new then anyway.
    /// </summary>
    private bool TrySpawn(bool filling, int among)
    {
        if (among == 0) return false;

        Street street = among < _streets.Count ? _streets[_nearest[_random.Next(among)]] : _streets[_random.Next(among)];
        (Crossing from, Heading heading) = (street.From, street.Heading);
        var leg = new Leg(from, heading, _random.Next(Roads.LaneCount(from, heading)));
        Course lane = Course.Line(Roads.Start(leg), Roads.End(leg));

        float along = _random.NextSingle() * lane.Length;
        Vector2 at = lane.At(along, out Vector2 direction);

        var place = new Vector3(at.X, Roads.Level, at.Y);
        float distance = Vector3.Distance(place, _player);
        if (distance > _reach || distance < (filling ? 25f : NearestSpawn)) return false;

        if (!filling && distance < NearestSeenSpawn && Vector3.Dot(Vector3.Normalize(place - _eye), _looking) > 0.5f) return false;

        // Room for the car itself, for whoever comes up behind it, and to get going
        _space.Focus(place, 40f, null);
        for (float ahead = -16f; ahead <= 24f; ahead += LookStep)
            if (!ClearAt(at + direction * ahead, direction, sides: MathF.Abs(ahead) < 4f))
                return false;

        CarKind kind = PickKind();
        byte paint = kind == CarKind.Taxi ? _materials.TaxiPaint : _materials.Paints[_random.Next(_materials.Paints.Length - 1)];

        var car = new Car { Body = CarModel.Build(kind, paint, _materials), Kind = kind, Whole = true };

        // No faster than it can still stop at the line: the crossing has not let it in yet
        float toLine = lane.Length - along - Roads.LineBefore(leg) - car.HalfLength;
        car.Route = new Route { Leg = leg, Lane = lane, Along = along, Speed = MathF.Min(Roads.SpeedLimit(leg) * 0.8f, SpeedToReach(0f, toLine - 0.3f)) };
        PlanAhead(car.Route);
        Pose(car);

        _cars.Add(car);
        _byBody[car.Body] = car;
        _host.AddBody(car.Body);

        // The next car to appear in this frame has to see this one
        _space.Refresh(_host.Bodies);
        return true;
    }

    private CarKind PickKind()
    {
        int total = 0;
        foreach ((_, int weight) in Fleet) total += weight;

        int pick = _random.Next(total);
        foreach ((CarKind kind, int weight) in Fleet)
        {
            if (pick < weight) return kind;
            pick -= weight;
        }

        return CarKind.Sedan;
    }

    /// <summary>
    /// Chooses the lane after the one the car is on: straight on more often than not, a turn
    /// where a street leads off, and back the way it came where the street ends. On a boulevard
    /// the lane next to the centre line may turn left and the outer one right.
    /// </summary>
    private void PlanAhead(Route route)
    {
        Leg leg = route.Leg;
        Crossing crossing = leg.To;
        Heading heading = leg.Heading;
        bool twoLanes = Roads.LaneCount(leg.From, heading) == 2;

        Span<(Heading Heading, float Weight)> ways = stackalloc (Heading, float)[3];
        int count = 0;

        for (int pass = 0; pass < 2 && count == 0; pass++)
        {
            bool anyLane = pass == 1;

            if (Roads.IsOpen(crossing, heading)) ways[count++] = (heading, 5f);
            if (Roads.IsOpen(crossing, Roads.RightTurn(heading)) && (anyLane || !twoLanes || leg.Lane == 1)) ways[count++] = (Roads.RightTurn(heading), 2.5f);
            if (Roads.IsOpen(crossing, Roads.LeftTurn(heading)) && (anyLane || !twoLanes || leg.Lane == 0)) ways[count++] = (Roads.LeftTurn(heading), 2f);
        }

        Heading onward = Roads.Reverse(heading);

        if (count > 0)
        {
            float total = 0f;
            for (int i = 0; i < count; i++) total += ways[i].Weight;

            float pick = _random.NextSingle() * total;
            onward = ways[count - 1].Heading;

            for (int i = 0; i < count; i++)
            {
                if (pick < ways[i].Weight)
                {
                    onward = ways[i].Heading;
                    break;
                }

                pick -= ways[i].Weight;
            }
        }

        int lane = 0;
        if (Roads.LaneCount(crossing, onward) == 2)
        {
            if (onward == heading) lane = twoLanes ? leg.Lane : _random.Next(2);
            else if (onward == Roads.RightTurn(heading)) lane = 1;
        }

        route.Next = new Leg(crossing, onward, lane);
        route.Bend = Course.Bend(Roads.End(leg), Roads.Along(heading), Roads.Start(route.Next), Roads.Along(onward));
    }

    private static float BendSpeed(Route route)
    {
        Heading from = route.Leg.Heading;
        Heading to = route.Next.Heading;

        if (to == from) return MathF.Min(Roads.SpeedLimit(route.Leg), Roads.SpeedLimit(route.Next));
        if (to == Roads.RightTurn(from)) return RightBendSpeed;
        return to == Roads.LeftTurn(from) ? LeftBendSpeed : TurnRoundSpeed;
    }

    private void DriveInTraffic(Car car, float dt, bool look)
    {
        Route route = car.Route!;

        Vector2 at = route.Course.At(route.Along, out _);
        if (Vector2.Distance(at, new Vector2(_player.X, _player.Z)) > _reach + KeepBeyond)
        {
            Remove(car);
            return;
        }

        if (look && !LookAhead(car)) return;

        Crossing crossing = route.Leg.To;
        float limit = BendSpeed(route);

        if (!route.Bending)
        {
            float toBend = route.Lane.Length - route.Along;
            limit = MathF.Min(Roads.SpeedLimit(route.Leg), SpeedToReach(limit, toBend));

            // The line is where the bumper stops short of the pedestrian crossing
            float toLine = toBend - Roads.LineBefore(route.Leg) - car.HalfLength;
            bool first = route.Gap >= toLine;

            if (!route.MayCross && toLine < AskWithin && first)
            {
                _rightOfWay.Ask(crossing, car, route.Leg.Heading, route.Next.Heading, _time);
                route.MayCross = _rightOfWay.MayCross(crossing, car);
            }

            // Let in, but no room on the far side yet: wait at the line, and after a while let others go first
            float through = toBend + route.Bend.Length + car.HalfLength * 2f + StandingGap;
            bool noRoom = route.MayCross && toLine > 0f && route.Gap < through - car.HalfLength;

            if (noRoom)
            {
                route.Held += dt;
                if (route.Held > 2f)
                {
                    _rightOfWay.Leave(crossing, car);
                    route.MayCross = false;
                    route.Held = 0f;
                }
            }
            else
            {
                route.Held = 0f;
            }

            if (!route.MayCross || noRoom) limit = MathF.Min(limit, SpeedToReach(0f, toLine - 0.3f));
        }

        limit = MathF.Min(limit, SpeedToReach(0f, route.Gap - (route.Ahead == InTheWay.GoingRound ? RoomForGoingRound : StandingGap)));
        if (route.Swerve != 0f) limit = MathF.Min(limit, PassingSpeed);

        route.Speed = route.Speed < limit
            ? MathF.Min(limit, route.Speed + Acceleration * dt)
            : MathF.Max(limit, route.Speed - HardBraking * dt);

        float step = route.Speed * dt;
        route.Along += step;
        route.Gap -= step;

        if (!route.Bending && route.Along >= route.Lane.Length)
        {
            if (route.MayCross)
            {
                route.Along -= route.Lane.Length;
                route.Bending = true;
            }
            else
            {
                // Came out of nowhere too close to the crossing to stop at the line: it stops here, not in the cross traffic
                route.Along = route.Lane.Length;
                route.Speed = 0f;
            }
        }

        if (route.Bending && route.Along >= route.Bend.Length)
        {
            route.Along -= route.Bend.Length;
            route.Bending = false;
            route.Leaving = crossing;
            route.MayCross = false;
            route.Leg = route.Next;
            route.Lane = Course.Line(Roads.Start(route.Leg), Roads.End(route.Leg));
            PlanAhead(route);
        }

        if (route.Leaving is { } behind && !route.Bending && route.Along > car.HalfLength + 1f)
        {
            _rightOfWay.Leave(behind, car);
            route.Leaving = null;
        }

        // Out of the lane on the way round something, and back into it; the car points the way it moves
        bool goingRound = route.Swerve != 0f && !route.Bending && route.Along < route.SwerveUntil;
        float aside = MoveTowards(route.Aside, goingRound ? route.Swerve : 0f, (goingRound ? route.SwerveSlope : ReturnSlope) * step);
        float lean = step > 1e-4f ? MathF.Atan2(aside - route.Aside, step) : route.Lean;

        route.Aside = aside;
        route.Lean += (lean - route.Lean) * (1f - MathF.Exp(-10f * dt));
        route.Askew *= MathF.Exp(-2.5f * dt);
        if (!goingRound && aside == 0f) route.Swerve = 0f;

        // All the way over: from here on the other lane is the car's own
        if (route.ChangingTo is { } lane && goingRound && aside == route.Swerve)
        {
            if (route.MayCross) _rightOfWay.Leave(crossing, car);

            route.Leg = route.Leg with { Lane = lane };
            route.Lane = Course.Line(Roads.Start(route.Leg), Roads.End(route.Leg));
            route.Aside = 0f;
            route.Swerve = 0f;
            route.ChangingTo = null;
            route.MayCross = false;
            PlanAhead(route);
        }

        Pose(car);

        car.Stood = route.Speed < 0.2f ? car.Stood + dt : 0f;
        if (car.Stood > TowAfter && !Seen(car.Body.Position)) Remove(car);
    }

    /// <summary>Could the player notice a car vanishing here? Next to them, or where they are looking and near enough to make out.</summary>
    private bool Seen(Vector3 place)
    {
        float distance = Vector3.Distance(place, _eye);
        if (distance < 30f) return true;

        return distance < 160f && Vector3.Dot((place - _eye) / distance, _looking) > 0.5f;
    }

    /// <summary>The speed from which braking gently still gets down to <paramref name="speed"/> within <paramref name="metres"/></summary>
    private static float SpeedToReach(float speed, float metres)
        => MathF.Sqrt(speed * speed + 2f * Braking * MathF.Max(0f, metres));

    /// <summary>Puts a car in traffic where its route has it: on the road, looking along its way</summary>
    private static void Pose(Car car)
    {
        Route route = car.Route!;
        Vector2 at = route.Course.At(route.Along, out Vector2 direction);

        if (route.Aside != 0f || route.Askew != 0f || route.Lean != 0f)
        {
            var right = new Vector2(-direction.Y, direction.X);
            at += right * route.Aside;

            (float sin, float cos) = MathF.SinCos(route.Askew + route.Lean);
            direction = direction * cos + right * sin;
        }

        const float centreAboveRoad = (CarModel.GridSize * 0.5f - CarModel.GroundRow) * CarModel.VoxelSize;

        car.Body.Spin = 0f;
        car.Body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-direction.Y, direction.X));
        car.Body.Position = new Vector3(at.X, Roads.Level + centreAboveRoad, at.Y);
    }

    /// <summary>
    /// What a driver sees: whether the road still carries the car, and how far ahead the way is
    /// free. False when the car left traffic over it: the road is gone from under a wheel, or
    /// something stands so close in its way that no braking helps, and physics takes over.
    /// </summary>
    private bool LookAhead(Car car)
    {
        Route route = car.Route!;
        Vector2 at = route.PointAhead(0f, out Vector2 direction);
        var right = new Vector2(-direction.Y, direction.X);
        at += right * route.Aside;

        _space.Focus(new Vector3(at.X, Roads.Level, at.Y), LookSpots * LookStep + 8f, car.Body);

        float axle = car.HalfLength - 0.9f;
        foreach ((float along, float aside) in stackalloc[] { (axle, 0.75f), (axle, -0.75f), (-axle, 0.75f), (-axle, -0.75f) })
        {
            Vector2 wheel = at + direction * along + right * aside;

            bool carried = Carries(wheel, direction, 0.08f) &&
                           !_space.IsSolid(new Vector3(wheel.X, Roads.Level + 0.12f, wheel.Y), out _);
            if (carried) continue;

            Release(car, "the road is gone from under it");
            return false;
        }

        if (Touches(car))
        {
            Release(car, "it ran into something");
            return false;
        }

        float gap = float.MaxValue;
        InTheWay there = InTheWay.Nothing;
        bool solid = false;

        for (int spot = 0; spot < LookSpots; spot++)
        {
            float ahead = LookFrom + spot * LookStep;
            Vector2 point = route.PointAhead(car.HalfLength + ahead, out Vector2 facing);
            point += new Vector2(-facing.Y, facing.X) * route.AsideAhead(car.HalfLength + ahead);

            there = WhatIsAt(point, facing, sides: spot < 6);
            solid = there != InTheWay.Nothing;
            if (!solid && PlayerAt(point)) there = InTheWay.Traffic;
            if (there == InTheWay.Nothing) continue;

            // Whatever it is could begin anywhere between this spot and the one before
            gap = ahead - LookStep * 0.5f;
            break;
        }

        route.Gap = gap;
        route.Ahead = there;

        // Too close to stop for: the car is no longer driven, it crashes
        if (solid && route.Speed * route.Speed > 2f * HardBraking * MathF.Max(0f, gap) + 4f)
        {
            Release(car, "something is in its way, too close to stop for");
            return false;
        }

        // Something that will not go away: round it, if there is a way
        if (there == InTheWay.Obstacle && route.Swerve == 0f && !route.Bending) TryGoRound(car, gap);

        return true;
    }

    /// <summary>Is the road at a point free to drive over?</summary>
    private bool ClearAt(Vector2 point, Vector2 facing, bool sides) => WhatIsAt(point, facing, sides) == InTheWay.Nothing;

    /// <summary>Is there road to roll on at a point, this far under its surface? A gap no longer than a tyre's footprint does not count as none.</summary>
    private bool Carries(Vector2 point, Vector2 facing, float below)
    {
        float height = Roads.Level - below;
        Vector2 span = facing * TyreSpan;

        return _space.IsSolid(new Vector3(point.X, height, point.Y), out _) ||
               _space.IsSolid(new Vector3(point.X + span.X, height, point.Y + span.Y), out _) ||
               _space.IsSolid(new Vector3(point.X - span.X, height, point.Y - span.Y), out _);
    }

    /// <summary>Is the player standing here, on foot? At the wheel of a car they are that car, which everybody sees anyway.</summary>
    private bool PlayerAt(Vector2 point)
        => Driven == null && _player.Y > Roads.Level - 1f && _player.Y < Roads.Level + 2.2f &&
           Vector2.DistanceSquared(point, new Vector2(_player.X, _player.Z)) < 1.3f * 1.3f;

    // --- Between traffic and physics ---

    /// <summary>Out of traffic: from here on the car moves by what it is, starting with the speed it had</summary>
    private void Release(Car car, string why)
    {
        Vector3 velocity = car.Route!.Velocity;

        _rightOfWay.Forget(car);
        car.Route = null;
        car.Stuck = 0f;
        car.GaveUp = false;
        car.Physics = new CarPhysics(car.Body, AnatomyOf(car), velocity) { Powered = true };

        LeftTraffic?.Invoke(car, why);
    }

    /// <summary>Back into traffic, on the lane the car has steered itself into</summary>
    private void Rejoin(Car car, Leg leg, float along, float aside, float askew)
    {
        Vector3 velocity = car.Physics!.Velocity;
        Vector2 direction = Roads.Along(leg.Heading);

        car.Physics = null;
        car.Route = new Route
        {
            Leg = leg,
            Lane = Course.Line(Roads.Start(leg), Roads.End(leg)),
            Along = along,
            Aside = aside,
            Askew = askew,
            Speed = MathF.Max(0f, velocity.X * direction.X + velocity.Z * direction.Y),
        };

        PlanAhead(car.Route);
        Pose(car);
    }

    private void Remove(Car car)
    {
        Forget(car);
        _host.RemoveBody(car.Body);
    }

    /// <summary>The body is no longer a car of the city's, though it may well stay in the scene</summary>
    private void Forget(Car car)
    {
        _rightOfWay.Forget(car);
        _cars.Remove(car);
        _byBody.Remove(car.Body);
        if (car == Driven) LeaveTheWheel();
    }

    // --- Cars on their own ---

    private void DriveFree(Car car, float dt, bool look)
    {
        CarPhysics physics = car.Physics!;

        // Outside the loaded world there is no ground: the car waits for it to come back
        if (!_space.IsLoaded(physics.Position)) return;

        if (physics.Position.Y < -40f)
        {
            Remove(car);
            return;
        }

        bool able = physics.Anatomy.Drives && !car.GaveUp;

        // The player's own car has no driver of the city's: the player drives it, or it stands where they left it
        if (car == Driven)
        {
            Controls.Apply(physics, dt);
        }
        else if (car.Taken)
        {
            CarControls.Park(physics);
        }
        else
        {
            physics.Powered = able;

            if (able && look && Steer(car)) return;

            if (!able)
            {
                physics.Steer = 0f;
                car.Holding = false;
            }

            // The foot on the brake: down hard once the driver has given up or stands behind something, lightly when the car is well over its speed
            bool tooFast = able && Vector3.Dot(physics.Velocity, physics.Forward) > physics.TargetSpeed + 2.5f;
            physics.Brake = car.GaveUp || car.Holding ? 1f : tooFast ? 0.3f : 0f;
        }

        if (!physics.Asleep)
        {
            _space.Focus(physics.Position, physics.Anatomy.Radius + 1.5f, car.Body);
            physics.Advance(_space, dt, Gravity);
            physics.Pose(car.Body);

            foreach (VoxelBody touched in physics.Touched)
            {
                if (!_byBody.TryGetValue(touched, out Car? other)) continue;

                // Whoever is run into is no longer just driving along either
                if (other.Route != null) Release(other, "it was run into");
                else other.Physics!.Wake();
            }

            Impact impact = physics.TakeImpact(_blows);
            if (impact.Knock > 2.5f) Crashed?.Invoke(impact.At, impact.Knock);
            if (!Dent(car, impact)) return;
        }

        // Nobody gives up on the player's car for them, and nobody takes it away
        if (car.Taken) return;

        // The engine pulls and the car gets nowhere: after a while the driver lets it be. Creeping
        // up behind somebody who is waiting is not that. Wheels in the air is: there is nothing to drive with.
        bool nowhere = physics.Asleep || physics.Velocity.LengthSquared() < 0.4f * 0.4f;
        bool trying = able && !car.Holding && (physics.TargetSpeed > 1.5f || physics.WheelsDown == 0);

        car.Backing = MathF.Max(0f, car.Backing - dt);
        car.Stuck = trying && nowhere ? car.Stuck + dt : 0f;
        if (car.Stuck > GiveUpAfter) car.GaveUp = true;

        // Not for good: the way may have cleared since. On its wheels, a car is tried again every so often.
        car.GivenUpFor = car.GaveUp ? car.GivenUpFor + dt : 0f;
        if (car.GivenUpFor > TryAgainAfter && physics.Anatomy.Drives && physics.Up.Y > 0.9f && physics.WheelsDown >= 3)
        {
            car.GaveUp = false;
            car.Stuck = 0f;
            car.BackedOut = 0;
            physics.Wake();
        }

        // A car of the traffic, still whole, that has come to rest for good: nobody is coming to drive it away
        car.Stood = car.Whole && !car.Placed && nowhere ? car.Stood + dt : 0f;
        if (car.Stood > TowAfter && !Seen(car.Body.Position)) Remove(car);
    }

    /// <summary>
    /// The driver of a car on its own: straight ahead with the foot down, and on a street into
    /// the nearest lane, slowing for whatever is in the way. True when that got the car back
    /// into traffic.
    /// </summary>
    private bool Steer(Car car)
    {
        CarPhysics physics = car.Physics!;
        VoxelBody body = car.Body;

        Vector3 forward = physics.Forward;
        var facing = new Vector2(forward.X, forward.Z);
        var at = new Vector2(body.Position.X, body.Position.Z);

        // Roughly upright at the height of the road. Half a car leans on its cut end, so it is its weight that is looked at.
        float wheelsAt = body.ToWorld(new Vector3(body.Size * 0.5f, CarModel.GroundRow, body.Size * 0.5f)).Y;
        bool onRoad = physics.Up.Y > 0.85f && physics.Position.Y > Roads.Level + 0.1f && physics.Position.Y < Roads.Level + 1.4f;

        if (facing.LengthSquared() > 1e-6f) facing = Vector2.Normalize(facing);

        // Nobody is run over: with the player in front of the bonnet, the car stands
        bool playerAhead = false;
        for (float ahead = LookFrom; ahead < 9f && !playerAhead; ahead += LookStep)
            playerAhead = PlayerAt(at + facing * (car.HalfLength + ahead));

        if (playerAhead)
        {
            physics.TargetSpeed = 0f;
            car.Holding = true;
            return false;
        }

        if (!onRoad || !Roads.TryFind(at, facing, out Leg leg, out float along, out float aside, out float askew))
        {
            SteerClear(car);
            return false;
        }

        // The engine pulls and the car does not move, though the lane ahead looks free: it is
        // caught on something beside it or under it. Nothing a lane helps with; the driver backs
        // out by sight, and keeps at it until that is done.
        if (car.Stuck > 1f || car.Backing > 0f)
        {
            SteerClear(car);
            return false;
        }

        float steer = Math.Clamp(-(1.5f * askew + Math.Clamp(0.4f * aside, -0.5f, 0.5f)), -0.55f, 0.55f);
        physics.Steer = steer;

        // On a street it drives like the others do: not into the back of whoever is in front
        Vector2 direction = Roads.Along(leg.Heading);
        _space.Focus(physics.Position, 22f, body);

        float gap = float.MaxValue;
        InTheWay there = InTheWay.Nothing;
        for (float ahead = LookFrom; ahead < 16f; ahead += LookStep)
        {
            there = WhatIsAt(at + facing * (car.HalfLength + ahead), facing, sides: ahead < 6f);
            if (there == InTheWay.Nothing) continue;

            gap = ahead - LookStep * 0.5f;
            break;
        }

        // Behind traffic it waits. Behind something that will not go away there is nothing to
        // wait for: it gets round it by sight, and the lane has it back on the far side.
        if (there == InTheWay.Obstacle && gap < FeelFor - 1f)
        {
            SteerClear(car);
            return false;
        }

        physics.TargetSpeed = MathF.Min(FreeSpeed * (1f - 0.5f * MathF.Abs(steer) / 0.55f), SpeedToReach(0f, gap - StandingGap - 0.5f));

        // Standing behind something, the car comes to rest; it has to be woken when the way is free again
        bool hold = gap < StandingGap + 0.5f;
        if (car.Holding && !hold) physics.Wake();
        car.Holding = hold;

        bool settled = car.Whole && physics.Up.Y > 0.985f && physics.WheelsDown >= 4 && physics.Spin.LengthSquared() < 0.6f * 0.6f &&
                       MathF.Abs(wheelsAt - Roads.Level) < 0.06f;
        float speed = physics.Velocity.X * direction.X + physics.Velocity.Z * direction.Y;
        bool inLane = MathF.Abs(aside) < 0.5f && MathF.Abs(askew) < 0.15f && speed > 0.5f;

        // And with room ahead to drive as traffic does, or the next look ahead would throw it out again
        bool room = speed <= SpeedToReach(0f, gap - StandingGap - 1f);

        if (!settled || !inLane || !room) return false;

        Rejoin(car, leg, along, aside, askew);
        return true;
    }

    /// <summary>For the debug line: how many cars, and what they are doing</summary>
    public string Report
    {
        get
        {
            int moving = 0, resting = 0;
            foreach (Car car in _cars)
            {
                if (car.Physics == null) continue;
                if (car.Physics.Asleep) resting++;
                else moving++;
            }

            return $"{InTraffic} in traffic (of {_wanted}), {moving} on their own, {resting} at rest{(Driven != null ? ", one driven" : "")}";
        }
    }
}
