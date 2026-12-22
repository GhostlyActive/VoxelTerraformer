using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>What the car tests share: the materials, a world made of a formula, and a car to put into it</summary>
internal static class CarLab
{
    public const float Gravity = 18f;
    public const float FrameSeconds = 1f / 60f;

    public static readonly CarMaterials Materials = CarMaterials.Register();

    /// <summary>A space that is solid wherever a formula says so; nothing in it moves</summary>
    public sealed class Space(Func<Vector3, bool> solid, Func<Vector3, bool>? water = null) : ISolidSpace
    {
        public bool IsSolid(Vector3 point, out VoxelBody? body)
        {
            body = null;
            return solid(point);
        }

        public bool IsWater(Vector3 point) => water?.Invoke(point) ?? false;

        public Vector3 VelocityOf(VoxelBody body) => Vector3.Zero;
    }

    public static readonly Space Flat = new(point => point.Y < 0f);

    /// <summary>A car with its wheels on, or <paramref name="lift"/> metres above, a point of the ground, looking along +X</summary>
    public static VoxelBody Car(CarKind kind, Vector3 ground = default, float lift = 0f)
    {
        VoxelBody body = CarModel.Build(kind, Materials.Paints[3], Materials);
        body.Position = ground + new Vector3(0f, (CarModel.GridSize * 0.5f - CarModel.GroundRow) * CarModel.VoxelSize + lift, 0f);
        return body;
    }

    public static VoxelBody Cut(VoxelBody body, Func<int, int, int, bool> remove)
    {
        for (int y = 0; y < body.Size; y++)
        for (int z = 0; z < body.Size; z++)
        for (int x = 0; x < body.Size; x++)
            if (remove(x, y, z))
                body.Set(x, y, z, BlockRegistry.Air);

        return body;
    }

    public static VoxelBody FrontHalf() => Cut(Car(CarKind.Sedan), (x, _, _) => x < CarModel.GridSize / 2);
    public static VoxelBody RearHalf() => Cut(Car(CarKind.Sedan), (x, _, _) => x >= CarModel.GridSize / 2);

    public static CarAnatomy Anatomy(VoxelBody body) => CarAnatomy.Of(body, Materials)!;

    public static CarPhysics Start(VoxelBody body, bool powered = false, Vector3 velocity = default)
        => new(body, Anatomy(body), velocity) { Powered = powered, TargetSpeed = 9f };

    /// <summary>Simulates frame by frame, as the game does, and keeps the body where the physics has the car</summary>
    public static void Run(CarPhysics physics, VoxelBody body, ISolidSpace space, float seconds, Action? eachFrame = null)
    {
        for (int frame = 0; frame < seconds / FrameSeconds; frame++)
        {
            physics.Advance(space, FrameSeconds, Gravity);
            physics.Pose(body);
            eachFrame?.Invoke();
        }
    }

    /// <summary>Height of the underside of the wheels, as built, above the ground at 0</summary>
    public static float WheelsAt(VoxelBody body)
        => body.ToWorld(new Vector3(body.Size * 0.5f, CarModel.GroundRow, body.Size * 0.5f)).Y;
}

/// <summary>
/// The cars as they are built. A car is a voxel body that drives by what it is made of, so the
/// model is not decoration: four wheels that count as whole, an engine block of the size the
/// anatomy looks for, and two sides that are the same, or the car pulls to one of them.
/// </summary>
public class CarModelTests
{
    /// <summary>By name: the kinds themselves are the game's own business, and a test's arguments are public</summary>
    public static TheoryData<string> Kinds => new(Enum.GetNames<CarKind>());

    private static VoxelBody Built(string kind) => CarLab.Car(Enum.Parse<CarKind>(kind));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryCarHasFourWheelsAnEngineAndTheWeightOfACar(string kind)
    {
        CarAnatomy anatomy = CarLab.Anatomy(Built(kind));

        Assert.Equal(4, anatomy.Wheels.Count);
        Assert.Equal(4, anatomy.WholeWheels);
        Assert.Equal(2, anatomy.Wheels.Count(wheel => wheel.Front));
        Assert.All(anatomy.Wheels, wheel => Assert.Equal(CarModel.WheelVoxels, wheel.Voxels));
        Assert.True(anatomy.HasEngine);
        Assert.True(anatomy.Drives);
        Assert.InRange(anatomy.Mass, 900f, 1500f);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryCarStandsOnItsTyresAndNothingElse(string kind)
    {
        VoxelBody body = Built(kind);

        for (int z = 0; z < body.Size; z++)
        for (int x = 0; x < body.Size; x++)
        {
            for (int y = 0; y < CarModel.GroundRow; y++)
                Assert.Equal(BlockRegistry.Air, body.Get(x, y, z));

            int lowest = body.Get(x, CarModel.GroundRow, z);
            Assert.True(lowest == BlockRegistry.Air || lowest == CarLab.Materials.Tire, $"{kind} touches the ground with block {lowest} at {x}, {z}");
        }
    }

    /// <summary>The weight sits low, well under half the height: that is what keeps a car on its wheels</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void TheWeightSitsLowAndBetweenTheAxles(string kind)
    {
        CarAnatomy anatomy = CarLab.Anatomy(Built(kind));

        float height = (anatomy.CentreOfMass.Y - CarModel.GroundRow) * CarModel.VoxelSize;
        Assert.InRange(height, 0.4f, 0.75f);

        float rear = anatomy.Wheels.Where(wheel => !wheel.Front).Average(wheel => wheel.Centre.X);
        float front = anatomy.Wheels.Where(wheel => wheel.Front).Average(wheel => wheel.Centre.X);
        Assert.InRange(anatomy.CentreOfMass.X, rear + 2f, front - 2f);
        Assert.Equal(CarModel.GridSize * 0.5f, anatomy.CentreOfMass.Z, 3);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void BothSidesOfACarAreTheSame(string kind)
    {
        VoxelBody body = Built(kind);

        for (int y = 0; y < body.Size; y++)
        for (int z = 0; z < body.Size / 2; z++)
        for (int x = 0; x < body.Size; x++)
            Assert.Equal(body.Get(x, y, z), body.Get(x, y, body.Size - 1 - z));
    }

    /// <summary>
    /// Not only the voxels: the points the car touches the world with have to mirror too. With
    /// more of them on one side, a car dragging its cut end turned on the spot like a compass.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void TheTouchingPointsAreTheSameOnBothSides(string kind)
    {
        CarAnatomy anatomy = CarLab.Anatomy(Built(kind));

        foreach (ShellPoint point in anatomy.Shell)
        {
            var mirrored = new Vector3(point.Offset.X, point.Offset.Y, -point.Offset.Z);
            Assert.Contains(anatomy.Shell, other => other.Touch == point.Touch && Vector3.Distance(other.Offset, mirrored) < 1e-3f);
        }
    }

    [Fact]
    public void ATaxiIsASedanWithASignOnTheRoof()
    {
        VoxelBody taxi = CarModel.Build(CarKind.Taxi, CarLab.Materials.TaxiPaint, CarLab.Materials);
        VoxelBody sedan = CarModel.Build(CarKind.Sedan, CarLab.Materials.TaxiPaint, CarLab.Materials);

        int different = 0;
        for (int y = 0; y < taxi.Size; y++)
        for (int z = 0; z < taxi.Size; z++)
        for (int x = 0; x < taxi.Size; x++)
        {
            if (taxi.Get(x, y, z) == sedan.Get(x, y, z)) continue;

            Assert.Equal(CarLab.Materials.TaxiSign, taxi.Get(x, y, z));
            different++;
        }

        Assert.True(different > 0);
    }
}

/// <summary>
/// What is left of a car after a cut, read off its voxels. A photograph may cut anywhere, and
/// what the piece does afterwards follows from this alone: whether there is an engine in it,
/// which wheels are still whole, and where its weight sits.
/// </summary>
public class CarAnatomyTests
{
    [Fact]
    public void TheFrontHalfKeepsTheEngineAndTwoWheels()
    {
        CarAnatomy anatomy = CarLab.Anatomy(CarLab.FrontHalf());

        Assert.True(anatomy.HasEngine);
        Assert.Equal(2, anatomy.WholeWheels);
        Assert.All(anatomy.Wheels, wheel => Assert.True(wheel.Front));
        Assert.True(anatomy.Drives);
    }

    [Fact]
    public void TheRearHalfHasWheelsButNothingToDriveThem()
    {
        CarAnatomy anatomy = CarLab.Anatomy(CarLab.RearHalf());

        Assert.False(anatomy.HasEngine);
        Assert.Equal(2, anatomy.WholeWheels);
        Assert.All(anatomy.Wheels, wheel => Assert.False(wheel.Front));
        Assert.False(anatomy.Drives);
    }

    [Fact]
    public void TheHalvesWeighTogetherWhatTheCarWeighs()
    {
        float whole = CarLab.Anatomy(CarLab.Car(CarKind.Sedan)).Mass;
        float halves = CarLab.Anatomy(CarLab.FrontHalf()).Mass + CarLab.Anatomy(CarLab.RearHalf()).Mass;

        Assert.Equal(whole, halves, 1);
    }

    /// <summary>
    /// A cut takes the front of the two front wheels, column by column. With a sliver gone a
    /// wheel is still a wheel, and its centre is where it was; with a third of it gone it is
    /// rubber that drags, not a wheel that rolls.
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void AWheelRollsUntilTooMuchOfItIsCutOff(int columnsCut, bool stillRolls)
    {
        CarAnatomy whole = CarLab.Anatomy(CarLab.Car(CarKind.Sedan));
        Wheel front = whole.Wheels.First(wheel => wheel.Front);
        int firstCut = (int)front.Centre.X + CarModel.WheelDiameter / 2 + 1 - columnsCut;

        CarAnatomy cut = CarLab.Anatomy(CarLab.Cut(CarLab.Car(CarKind.Sedan), (x, _, _) => x >= firstCut));

        Assert.Equal(4, cut.Wheels.Count);
        Assert.Equal(stillRolls ? 4 : 2, cut.WholeWheels);
        Assert.Equal(cut.WholeWheels, cut.Mounts.Length);
        Assert.Equal(!stillRolls, cut.Shell.Any(point => point.Touch == Touch.Rubber));
        Assert.DoesNotContain(whole.Shell, point => point.Touch == Touch.Rubber);

        if (stillRolls)
            Assert.Contains(cut.Wheels, wheel => wheel.Voxels < CarModel.WheelVoxels && wheel.Centre == front.Centre);
    }

    [Fact]
    public void WithoutTheEngineBlockNothingDrives()
    {
        VoxelBody body = CarLab.Car(CarKind.Pickup);
        for (int y = 0; y < body.Size; y++)
        for (int z = 0; z < body.Size; z++)
        for (int x = 0; x < body.Size; x++)
            if (body.Get(x, y, z) == CarLab.Materials.Engine)
                body.Set(x, y, z, BlockRegistry.Air);

        CarAnatomy anatomy = CarLab.Anatomy(body);

        Assert.Equal(4, anatomy.WholeWheels);
        Assert.False(anatomy.HasEngine);
        Assert.False(anatomy.Drives);
    }

    [Fact]
    public void NothingLeftIsNoCar()
    {
        VoxelBody body = CarLab.Cut(CarLab.Car(CarKind.Coupe), (_, _, _) => true);

        Assert.Null(CarAnatomy.Of(body, CarLab.Materials));
    }

    /// <summary>
    /// A frame cuts through voxels at a finer grain than the voxel. One with most of it gone is
    /// neither weight nor something to stand on; one that lost a corner still is.
    /// </summary>
    [Fact]
    public void AVoxelCountsWhileHalfOfItIsLeft()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan);
        int before = CarLab.Anatomy(body).Voxels;

        (int x, int y, int z) roof = (16, 0, 16);
        for (int y = body.Size - 1; y >= 0 && roof.y == 0; y--)
            if (body.Get(16, y, 16) != BlockRegistry.Air)
                roof.y = y;

        body.SetRefinement(roof.x, roof.y, roof.z, Field(solidLayers: 6));
        Assert.Equal(before, CarLab.Anatomy(body).Voxels);

        body.SetRefinement(roof.x, roof.y, roof.z, Field(solidLayers: 2));
        Assert.Equal(before - 1, CarLab.Anatomy(body).Voxels);

        static byte[] Field(int solidLayers)
        {
            byte[] field = SubVoxels.NewEmpty();
            for (int cellZ = 0; cellZ < SubVoxels.Divisions; cellZ++)
            for (int cellY = 0; cellY < solidLayers; cellY++)
            for (int cellX = 0; cellX < SubVoxels.Divisions; cellX++)
                SubVoxels.Set(field, cellX, cellY, cellZ, 255f);

            return field;
        }
    }
}

/// <summary>
/// How a car moves once it is on its own: by gravity, its wheels and its engine, among things
/// that are simply solid or not. These are the promises the game makes about a photographed car:
/// with engine and wheels it drives, with wheels alone it rolls, without them it stays where it
/// lands; nothing falls through the ground, and nothing moves that has no reason to.
/// </summary>
public class CarPhysicsTests
{
    public static TheoryData<string> Kinds => CarModelTests.Kinds;

    /// <summary>The ground falling away towards +X at an angle given in degrees</summary>
    private static CarLab.Space Slope(float degrees, float sideways = 0f)
    {
        float fall = MathF.Tan(degrees * MathF.PI / 180f);
        return new CarLab.Space(point => point.Y < -point.X * fall - point.Z * sideways);
    }

    private static float Flat(Vector3 from, Vector3 to) => new Vector2(to.X - from.X, to.Z - from.Z).Length();

    [Theory]
    [MemberData(nameof(Kinds))]
    public void AStandingCarStaysWhereItIsAndComesToRest(string kind)
    {
        VoxelBody body = CarLab.Car(Enum.Parse<CarKind>(kind));
        CarPhysics physics = CarLab.Start(body);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, CarLab.Flat, 2f);

        Assert.True(physics.Asleep);
        Assert.True(Flat(start, physics.Position) < 0.02f);
        Assert.True(physics.Up.Y > 0.9995f);

        // On its springs it rides where its tyres just touch: a traffic car handed to the physics does not hop
        Assert.InRange(CarLab.WheelsAt(body), -0.02f, 0.02f);
    }

    [Fact]
    public void ADroppedCarLandsOnItsWheels()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan, lift: 3f);
        CarPhysics physics = CarLab.Start(body);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, CarLab.Flat, 4f);

        Assert.True(physics.Asleep);
        Assert.True(physics.Up.Y > 0.999f);
        Assert.True(Flat(start, physics.Position) < 0.1f);
        Assert.InRange(CarLab.WheelsAt(body), -0.02f, 0.02f);
    }

    /// <summary>At the end of a long fall a car moves a quarter of a block per step; the ground still has to stop it</summary>
    [Fact]
    public void AFallFromAHundredMetresEndsOnTheGround()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan, lift: 100f);
        CarPhysics physics = CarLab.Start(body);

        float fastest = 0f;
        float lowest = float.MaxValue;
        CarLab.Run(physics, body, CarLab.Flat, 9f, () =>
        {
            fastest = MathF.Max(fastest, physics.Velocity.Length());
            lowest = MathF.Min(lowest, CarLab.WheelsAt(body));
        });

        Assert.True(fastest > 50f, $"it only reached {fastest} m/s");
        Assert.True(lowest > -0.35f, $"the wheels went {-lowest} m into the ground");
        Assert.True(physics.Asleep);
        Assert.InRange(CarLab.WheelsAt(body), -0.02f, 0.02f);
    }

    [Fact]
    public void WithEngineAndWheelsACarDrivesStraightAhead()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan);
        CarPhysics physics = CarLab.Start(body, powered: true);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, CarLab.Flat, 6f);

        Assert.True(physics.Position.X - start.X > 40f);
        Assert.InRange(physics.Position.Z, -0.2f, 0.2f);
        Assert.InRange(physics.Velocity.X, 8.8f, 9.2f);
        Assert.True(physics.Up.Y > 0.999f);
        Assert.Equal(4, physics.WheelsDown);
    }

    [Fact]
    public void TurnedFrontWheelsTakeTheCarRoundToThatSide()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan);
        CarPhysics physics = CarLab.Start(body, powered: true);
        physics.TargetSpeed = 5f;
        physics.Steer = 0.3f;

        CarLab.Run(physics, body, CarLab.Flat, 4f);

        // Right is +Z for a car looking along +X
        Assert.True(physics.Position.Z > 3f, $"it ended at z = {physics.Position.Z}");
        Assert.True(physics.Forward.Z > 0.5f);
        Assert.True(physics.Up.Y > 0.99f);
    }

    [Fact]
    public void AWallStopsACarAndItComesToRestAgainstIt()
    {
        const float wall = 12f;
        var space = new CarLab.Space(point => point.Y < 0f || point.X > wall);

        VoxelBody body = CarLab.Car(CarKind.Sedan);
        CarPhysics physics = CarLab.Start(body, powered: true);
        float bumper = (CarModel.GridSize - 1 - physics.Anatomy.CentreOfMass.X) * CarModel.VoxelSize;

        float furthest = 0f;
        CarLab.Run(physics, body, space, 6f, () => furthest = MathF.Max(furthest, physics.Position.X + bumper));

        Assert.True(furthest < wall + 0.15f, $"the bumper went {furthest - wall} m into the wall");
        Assert.True(furthest > wall - 0.1f);
        Assert.True(physics.Asleep);
    }

    [Fact]
    public void TheHalfWithTheEngineDrivesOffDraggingItsOpenEnd()
    {
        VoxelBody body = CarLab.FrontHalf();
        CarPhysics physics = CarLab.Start(body, powered: true);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, CarLab.Flat, 6f);

        Assert.True(Flat(start, physics.Position) > 25f);

        // The nose is up: it rides on its two wheels and on the edge of the cut
        Assert.True(physics.Forward.Y > 0.1f);
        Assert.True(physics.Up.Y > 0.9f);
    }

    /// <summary>
    /// Faster than its driver wants, half a car is held back by its engine, through the one
    /// axle it has left. Held back as hard as the engine can pull, it stood on its nose.
    /// </summary>
    [Fact]
    public void TheEngineHoldsHalfACarBackWithoutStandingItOnItsNose()
    {
        VoxelBody body = CarLab.FrontHalf();
        CarPhysics physics = CarLab.Start(body, powered: true, velocity: new Vector3(13f, 0f, 0f));
        physics.TargetSpeed = 6f;

        float nose = 1f;
        CarLab.Run(physics, body, CarLab.Flat, 5f, () => nose = MathF.Min(nose, physics.Forward.Y));

        Assert.True(nose > -0.12f, $"its nose went down to {nose}");
        Assert.InRange(physics.Velocity.X, 5.5f, 6.5f);
    }

    [Fact]
    public void TheHalfWithoutTheEngineStaysWhereItIsOnTheFlat()
    {
        VoxelBody body = CarLab.RearHalf();
        CarPhysics physics = CarLab.Start(body, powered: true);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, CarLab.Flat, 5f);

        Assert.True(Flat(start, physics.Position) < 0.1f, $"it crept {Flat(start, physics.Position)} m");
        Assert.True(physics.Asleep);
    }

    [Fact]
    public void WheelsAloneRollDownhill()
    {
        VoxelBody whole = CarLab.Car(CarKind.Sedan, lift: 0.3f);
        CarPhysics rolling = CarLab.Start(whole);
        CarLab.Run(rolling, whole, Slope(12f), 5f);

        Assert.True(rolling.Position.X > 30f);
        Assert.InRange(rolling.Position.Z, -0.3f, 0.3f);
        Assert.Equal(4, rolling.WheelsDown);

        // Half a car rolls too, held back by the end it drags
        VoxelBody half = CarLab.RearHalf();
        half.Position += new Vector3(0f, 0.3f, 0f);
        CarPhysics dragging = CarLab.Start(half);
        Vector3 start = dragging.Position;
        CarLab.Run(dragging, half, Slope(12f), 5f);

        Assert.InRange(dragging.Position.X - start.X, 2f, rolling.Position.X);
    }

    [Fact]
    public void ABrakedCarHoldsOnASlope()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan, lift: 0.3f);
        CarPhysics physics = CarLab.Start(body);
        physics.Brake = 1f;

        CarLab.Run(physics, body, Slope(8f, sideways: 0.05f), 1.5f);
        Vector3 settled = physics.Position;
        CarLab.Run(physics, body, Slope(8f, sideways: 0.05f), 4f);

        Assert.True(Vector3.Distance(settled, physics.Position) < 0.02f);
        Assert.True(physics.Asleep);
    }

    [Fact]
    public void TheEngineTakesACarUphill()
    {
        float rise = MathF.Tan(8f * MathF.PI / 180f);
        var space = new CarLab.Space(point => point.Y < point.X * rise);

        VoxelBody body = CarLab.Car(CarKind.Sedan, lift: 0.3f);
        CarPhysics physics = CarLab.Start(body, powered: true);

        CarLab.Run(physics, body, space, 7f);

        Assert.True(physics.Position.Y > 4f);
        Assert.True(physics.Velocity.Length() > 8.5f);
    }

    [Fact]
    public void ACarOnItsRoofGoesNowhere()
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan, lift: 2f);
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        CarPhysics physics = CarLab.Start(body, powered: true);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, CarLab.Flat, 5f);

        Assert.True(physics.Up.Y < -0.9f);
        Assert.Equal(0, physics.WheelsDown);
        Assert.True(Flat(start, physics.Position) < 1f);
        Assert.True(physics.Asleep);
    }

    private static VoxelBody OnItsRoof(float lift)
    {
        VoxelBody body = CarLab.Car(CarKind.Sedan, lift: lift);
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        return body;
    }

    /// <summary>
    /// The points a sliding car lies on know the ground they are in. The wall is a new surface
    /// to each of them, with its own way out: back, not up and over.
    /// </summary>
    [Fact]
    public void ACarSlidingOnItsRoofIsStoppedByAWall()
    {
        const float wall = 12f;
        var space = new CarLab.Space(point => point.Y < 0f || point.X > wall);

        VoxelBody body = OnItsRoof(lift: 1.2f);
        CarPhysics physics = CarLab.Start(body, velocity: new Vector3(14f, 0f, 0f));
        float nose = (CarModel.GridSize - 1 - physics.Anatomy.CentreOfMass.X) * CarModel.VoxelSize;

        // Down onto its roof first, and sliding
        CarLab.Run(physics, body, space, 0.5f);
        float lying = physics.Position.Y;

        float furthest = 0f;
        float highest = 0f;
        CarLab.Run(physics, body, space, 6f, () =>
        {
            furthest = MathF.Max(furthest, physics.Position.X + nose);
            highest = MathF.Max(highest, physics.Position.Y);
        });

        Assert.True(furthest > wall - 0.1f, $"it never reached the wall: {furthest}");
        Assert.True(furthest < wall + 0.2f, $"it went {furthest - wall} m into the wall");
        Assert.True(highest < lying + 0.3f, $"it climbed {highest - lying} m up the wall");
        Assert.True(physics.Asleep);
    }

    /// <summary>
    /// Sliding off level ground onto a slope too steep to lie on, a car goes on down it. Its
    /// points have to feel the new lie of the ground as they get there, not remember the old.
    /// </summary>
    [Fact]
    public void ACarSlidingOntoASteepSlopeGoesOnDown()
    {
        float fall = MathF.Tan(35f * MathF.PI / 180f);
        var space = new CarLab.Space(point => point.Y < (point.X < 6f ? 0f : -(point.X - 6f) * fall));

        VoxelBody body = OnItsRoof(lift: 1.2f);
        CarPhysics physics = CarLab.Start(body, velocity: new Vector3(14f, 0f, 0f));

        CarLab.Run(physics, body, space, 6f);

        Assert.True(physics.Position.X > 30f, $"it stopped at {physics.Position.X}");
        Assert.True(physics.Velocity.X > 5f, $"it is down to {physics.Velocity.X} m/s");
    }

    [Fact]
    public void ACarDrivesOffACliffAndCarriesOnWhereItLands()
    {
        var space = new CarLab.Space(point => point.Y < 0f && point.X < 15f || point.Y < -20f);

        VoxelBody body = CarLab.Car(CarKind.Sedan);
        CarPhysics physics = CarLab.Start(body, powered: true);

        float lowest = float.MaxValue;
        CarLab.Run(physics, body, space, 10f, () => lowest = MathF.Min(lowest, physics.Position.Y));

        Assert.True(physics.Position.X > 30f);
        Assert.True(lowest > -20.5f + 0.2f, $"it went down to {lowest}");
        Assert.InRange(physics.Position.Y, -20f, -18.5f);
    }

    /// <summary>
    /// Where a piece of street was put down, a gap a finger wide runs along its edge, slanting
    /// across the lanes. Wheels that stood on a single point each dropped into it one after the
    /// other, and the car went over.
    /// </summary>
    [Fact]
    public void ASeamInTheRoadDoesNotUpsetACar()
    {
        // A gap of twelve centimetres, deep, crossing the car's way at the angle a frame's side does
        (float sin, float cos) = MathF.SinCos(23.5f * MathF.PI / 180f);
        var space = new CarLab.Space(point => point.Y < 0f && MathF.Abs((point.X - 20f) * sin - point.Z * cos) > 0.06f);

        VoxelBody body = CarLab.Car(CarKind.Sedan);
        CarPhysics physics = CarLab.Start(body, powered: true);

        float leaning = 1f;
        float highest = 0f;
        CarLab.Run(physics, body, space, 6f, () =>
        {
            leaning = MathF.Min(leaning, physics.Up.Y);
            highest = MathF.Max(highest, CarLab.WheelsAt(body));
        });

        Assert.True(physics.Position.X > 40f);
        Assert.True(leaning > 0.999f, $"it leaned to {leaning}");
        Assert.True(highest < 0.03f, $"it hopped {highest} m");
        Assert.InRange(physics.Position.Z, -0.3f, 0.3f);
        Assert.InRange(physics.Velocity.X, 8.8f, 9.2f);
    }

    /// <summary>A piece put down a little too high is a step of two centimetres: a bump, not a kerb</summary>
    [Fact]
    public void ASmallStepInTheRoadIsABump()
    {
        var space = new CarLab.Space(point => point.Y < (point.X > 20f ? 0.02f : 0f));

        VoxelBody body = CarLab.Car(CarKind.Sedan);
        CarPhysics physics = CarLab.Start(body, powered: true);

        float leaning = 1f;
        CarLab.Run(physics, body, space, 6f, () => leaning = MathF.Min(leaning, physics.Up.Y));

        Assert.True(physics.Position.X > 40f);
        Assert.True(leaning > 0.995f, $"it leaned to {leaning}");
        Assert.InRange(CarLab.WheelsAt(body), 0f, 0.05f);
        Assert.InRange(physics.Velocity.X, 8.8f, 9.2f);
    }

    [Fact]
    public void InWaterACarSinksAndItsEngineIsDead()
    {
        // Water down to a floor ten metres below
        var space = new CarLab.Space(point => point.Y < -10f, water: point => point.Y < 1f);

        VoxelBody body = CarLab.Car(CarKind.Sedan, new Vector3(0f, -2f, 0f));
        CarPhysics physics = CarLab.Start(body, powered: true);
        Vector3 start = physics.Position;

        CarLab.Run(physics, body, space, 2f);
        Assert.True(physics.Submerged);
        Assert.InRange(physics.Velocity.Y, -3f, -0.5f);

        CarLab.Run(physics, body, space, 10f);
        Assert.True(physics.Asleep);
        Assert.True(physics.Position.Y < -9f);
        Assert.True(Flat(start, physics.Position) < 1f, "it drove under water");
    }

    /// <summary>However a car is thrown down, it ends up lying still on the ground and not in it</summary>
    [Theory]
    [InlineData(0.3f, 0.2f, 0.9f)]
    [InlineData(1.7f, -0.6f, 0.4f)]
    [InlineData(-2.4f, 1.1f, -0.3f)]
    [InlineData(3.0f, 0.1f, 2.2f)]
    public void ATumblingCarComesToRestOnTheGround(float aboutX, float aboutY, float aboutZ)
    {
        VoxelBody body = CarLab.Car(CarKind.Van, lift: 6f);
        body.Orientation = Quaternion.CreateFromYawPitchRoll(aboutY, aboutX, aboutZ);
        CarPhysics physics = CarLab.Start(body, velocity: new Vector3(6f, 0f, 3f));
        physics.Spin = new Vector3(aboutZ, aboutX, aboutY) * 2f;

        // On the brake, or a car that lands on its wheels would roll on for half a minute
        physics.Brake = 1f;

        float lowest = float.MaxValue;
        CarLab.Run(physics, body, CarLab.Flat, 14f, () => lowest = MathF.Min(lowest, physics.Position.Y));

        Assert.True(physics.Asleep, $"still moving at {physics.Velocity.Length()} m/s");
        Assert.True(lowest > 0.3f, $"its centre came down to {lowest} m");
        Assert.True(physics.Position.Y < 1.7f);
    }
}
