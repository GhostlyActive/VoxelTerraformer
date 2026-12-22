using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// Dents: what a crash breaks off a car. The harder the knock, the more goes, and it goes
/// where the car hit; a bump takes nothing, a crash at full speed takes the front as far as
/// the engine. The car is then what its voxels still say it is.
/// </summary>
public class DentTests
{
    /// <summary>What a car is made of, counted, to tell afterwards what a crash took and where</summary>
    private sealed record Made(int All, int Engine, int Glass, int BehindTheFront, int RearHalf)
    {
        /// <summary>Voxels from the rear bumper to well behind the front axle: nothing a crash in town reaches</summary>
        private const int FrontFrom = 20;

        public static Made Of(VoxelBody body)
        {
            int all = 0, engine = 0, glass = 0, behind = 0, rear = 0;

            for (int y = 0; y < body.Size; y++)
            for (int z = 0; z < body.Size; z++)
            for (int x = 0; x < body.Size; x++)
            {
                int block = body.Get(x, y, z);
                if (block == BlockRegistry.Air) continue;

                all++;
                if (block == CarLab.Materials.Engine) engine++;
                if (block == CarLab.Materials.Glass) glass++;
                if (x < FrontFrom) behind++;
                if (x < body.Size / 2) rear++;
            }

            return new Made(all, engine, glass, behind, rear);
        }
    }

    /// <summary>A crash: the car, what it was made of before and after, and the debris that flew</summary>
    private sealed record Crashed(Car Car, Made Before, Made After, List<Vector3> Debris, Vector3 WallAt, Vector3 Heading);

    /// <summary>A wall a metre and a half thick across a street, from under the road to well over a car's roof</summary>
    private static VoxelBody Wall(Vector3 centre, Vector3 across)
    {
        var wall = new VoxelBody("wall", VoxelBody.ChunkSize, 1.5f);
        bool alongX = MathF.Abs(across.X) > MathF.Abs(across.Z);

        for (int y = 15; y < 18; y++)
        for (int wide = 2; wide < 30; wide++)
            wall.Set(alongX ? wide : 16, y, alongX ? 16 : wide, BlockRegistry.Stone);

        wall.Position = new Vector3(centre.X, Roads.Level + 0.5f, centre.Z) - new Vector3(0.75f, 0f, 0.75f);
        return wall;
    }

    /// <summary>The player takes a car on a quiet street and stops it; from there tests send it into things</summary>
    private static (Car Car, Vector3 Heading) AtTheWheel(Streets streets)
    {
        streets.Run(5f);

        Car car = streets.Alone(ahead: 90f, where: leg => !Roads.IsBoulevard(leg.From, leg.Heading));
        Vector3 heading = Streets.Heading(car);

        streets.Cars.TakeTheWheel(car);
        streets.Cars.Controls = new CarControls(0f, 0f, true);
        streets.Run(3f);

        return (car, heading);
    }

    /// <summary>Sends a car that stands on its wheels off at a speed, with no foot on anything</summary>
    private static void Send(Streets streets, Car car, Vector3 velocity)
    {
        streets.Cars.Controls = CarControls.None;
        car.Physics!.Wake();
        car.Physics.Velocity = velocity;
    }

    /// <summary>A car the player has taken meets a wall across the street, six metres on, at <paramref name="speed"/> metres per second</summary>
    private static Crashed IntoAWall(Streets streets, float speed)
    {
        (Car car, Vector3 heading) = AtTheWheel(streets);
        VoxelBody body = car.Body;
        Made before = Made.Of(body);

        VoxelBody wall = Wall(body.Position + heading * (car.HalfLength + 6f), new Vector3(-heading.Z, 0f, heading.X));
        streets.AddBody(wall);

        // What breaks off this car, not off one of the traffic that meets the wall further along it
        var debris = new List<Vector3>();
        streets.Cars.BrokeOff += (at, _, _) =>
        {
            if (Vector3.Distance(at, body.Position) < 6f) debris.Add(at);
        };

        Send(streets, car, heading * speed);
        streets.Run(2.5f);

        return new Crashed(car, before, Made.Of(body), debris, wall.Position + new Vector3(0.75f, 0f, 0.75f), heading);
    }

    [Theory]
    [InlineData(2f)]
    [InlineData(5f)]
    public void ABumpLeavesACarAsItWas(float speed)
    {
        using var streets = new Streets(quiet: true);
        Crashed crash = IntoAWall(streets, speed);

        Assert.Equal(crash.Before, crash.After);
        Assert.Empty(crash.Debris);
        Assert.Null(crash.Car.Anatomy);
    }

    /// <summary>
    /// At the pace of the traffic, into a wall: the nose is dented and nothing else is. What
    /// broke off flies from where the car met the wall. The car is still a car, with its four
    /// wheels and its engine, and still one that no photograph ever cut.
    /// </summary>
    [Fact]
    public void ACrashBreaksOffWhatHitAndNothingElse()
    {
        using var streets = new Streets(quiet: true);
        Crashed crash = IntoAWall(streets, speed: 12f);
        Car car = crash.Car;

        Assert.InRange(crash.Before.All - crash.After.All, 40, 160);
        Assert.Equal(crash.Before.BehindTheFront, crash.After.BehindTheFront);
        Assert.Equal(crash.Before.Engine, crash.After.Engine);

        Assert.NotEmpty(crash.Debris);
        // On this side of the wall, from its face, three quarters of a metre before its middle, to as
        // deep as the knock reached. Whatever traffic met the wall from the other side is not this car's.
        float[] before = crash.Debris.Select(at => Vector3.Dot(crash.WallAt - at, crash.Heading)).Where(metres => metres > 0f).ToArray();
        Assert.True(before.Length > 10 && before.Min() > 0.5f && before.Max() < 2.5f, $"{before.Length} pieces of debris from {before.Min()} m to {before.Max()} m before the middle of the wall");

        Assert.Contains(car, streets.Cars.All);
        Assert.True(car.Whole);
        Assert.NotNull(car.Anatomy);
        Assert.Equal(crash.After.All, car.Anatomy!.Voxels);
        Assert.Same(car.Anatomy, car.Physics!.Anatomy);
        Assert.Equal(4, car.Anatomy.WholeWheels);
        Assert.True(car.Anatomy.Drives);

        // And it drives: back off the wall
        Vector3 at = car.Body.Position;
        streets.Cars.Controls = new CarControls(-1f, 0f, false);
        streets.Run(2f);
        Assert.True(Vector3.Dot(at - car.Body.Position, crash.Heading) > 3f);
    }

    /// <summary>
    /// The faster, the more, at every step: a crash in town costs the bumper, one on the open
    /// road the front of the car and its windscreen, and at full speed the front wheels are
    /// gone and the wall has reached the engine.
    /// </summary>
    [Fact]
    public void TheFasterTheCrashTheMoreBreaksOff()
    {
        Crashed At(float speed)
        {
            using var streets = new Streets(quiet: true);
            return IntoAWall(streets, speed);
        }

        int Lost(Crashed crash) => crash.Before.All - crash.After.All;

        float[] speeds = { 8f, 12f, 16f, 20f, 25f, CarControls.TopSpeed };
        Crashed[] crashes = speeds.Select(At).ToArray();

        for (int i = 1; i < crashes.Length; i++)
            Assert.True(Lost(crashes[i]) > Lost(crashes[i - 1]) + 20, $"{Lost(crashes[i - 1])} at {speeds[i - 1]} m/s, {Lost(crashes[i])} at {speeds[i]} m/s");

        Crashed inTown = crashes[0];
        Crashed flatOut = crashes[^1];

        Assert.InRange(Lost(inTown), 10, 90);
        Assert.Equal(inTown.Before.Engine, inTown.After.Engine);
        Assert.Equal(inTown.Before.Glass, inTown.After.Glass);
        Assert.Equal(4, inTown.Car.Anatomy!.WholeWheels);

        Assert.InRange(Lost(flatOut), 250, 500);
        Assert.True(flatOut.Before.Engine - flatOut.After.Engine >= 10, $"the engine lost {flatOut.Before.Engine - flatOut.After.Engine} voxels");
        Assert.True(flatOut.Before.Glass - flatOut.After.Glass >= 50, $"the glass lost {flatOut.Before.Glass - flatOut.After.Glass} voxels");
        Assert.Equal(2, flatOut.Car.Anatomy!.WholeWheels);
        Assert.All(flatOut.Car.Anatomy.Wheels.Where(wheel => wheel.Whole), wheel => Assert.False(wheel.Front));

        // One such crash does not stop the engine, and the back of the car is as it was
        Assert.True(flatOut.Car.Anatomy.HasEngine);
        Assert.Equal(flatOut.Before.RearHalf, flatOut.After.RearHalf);
    }

    /// <summary>
    /// The same wall, again and again at the speed of the open road. The engine block stands
    /// when the bodywork in front of it is gone, and takes the next crash itself: after a few
    /// of them it is dead, and the car is no longer one that drives.
    /// </summary>
    [Fact]
    public void AFewCrashesOnTheOpenRoadKillTheEngine()
    {
        using var streets = new Streets(quiet: true);
        Crashed crash = IntoAWall(streets, speed: 20f);
        Car car = crash.Car;

        Assert.True(car.Anatomy!.HasEngine);

        int crashes = 1;
        while (car.Anatomy!.HasEngine && crashes < 8)
        {
            // Stood back in front of the wall as it is, and sent into it once more
            Vector3 back = crash.WallAt - crash.Heading * (car.HalfLength + 7f);
            car.Body.Position = new Vector3(back.X, car.Body.Position.Y, back.Z);
            car.Physics = new CarPhysics(car.Body, car.Anatomy, crash.Heading * 20f);

            streets.Run(2.5f);
            crashes++;
        }

        Assert.InRange(crashes, 2, 5);
        Assert.False(car.Anatomy.Drives);
        Assert.Contains(car, streets.Cars.All);

        // The foot down does nothing now
        Vector3 at = car.Body.Position;
        streets.Cars.Controls = new CarControls(-1f, 0f, false);
        streets.Run(3f);
        Assert.True(Vector3.Distance(at, car.Body.Position) < 1f);
    }

    /// <summary>
    /// A post takes a notch out of the nose where it stands, not the whole nose: half a metre
    /// to the right of the car's middle, it leaves the left half of the car alone.
    /// </summary>
    [Fact]
    public void APostTakesANotchOutOfTheNose()
    {
        using var streets = new Streets(quiet: true);
        (Car car, Vector3 heading) = AtTheWheel(streets);
        VoxelBody body = car.Body;

        static int Half(VoxelBody body, bool right)
        {
            int solid = 0;
            for (int y = 0; y < body.Size; y++)
            for (int z = 0; z < body.Size; z++)
            for (int x = 0; x < body.Size; x++)
                if (z >= body.Size / 2 == right && body.Get(x, y, z) != BlockRegistry.Air)
                    solid++;

            return solid;
        }

        int left = Half(body, right: false);
        int right = Half(body, right: true);

        var post = new VoxelBody("post", VoxelBody.ChunkSize, 0.25f);
        for (int y = 4; y < 28; y++)
        for (int z = 15; z < 17; z++)
        for (int x = 15; x < 17; x++)
            post.Set(x, y, z, BlockRegistry.Stone);

        post.Position = body.Position + heading * (car.HalfLength + 6f) + new Vector3(-heading.Z, 0f, heading.X) * 0.5f;
        streets.AddBody(post);

        Send(streets, car, heading * 20f);
        streets.Run(2.5f);

        Assert.InRange(right - Half(body, right: true), 20, 120);
        Assert.InRange(left - Half(body, right: false), 0, 4);
    }

    /// <summary>
    /// Sideways into a wall at the pace of a car park. The wheels sit flush with the side of
    /// the car and meet the wall first, and they take it: wheels that roll are not what a knock
    /// like that breaks. The side of the car between them is dented.
    /// </summary>
    [Fact]
    public void AKnockOnTheFlankDentsTheSideAndLeavesTheWheelsOn()
    {
        using var streets = new Streets(quiet: true);
        (Car car, Vector3 heading) = AtTheWheel(streets);
        VoxelBody body = car.Body;

        int Count(Func<int, int, bool> which)
        {
            int count = 0;
            for (int y = 0; y < body.Size; y++)
            for (int z = 0; z < body.Size; z++)
            for (int x = 0; x < body.Size; x++)
            {
                int block = body.Get(x, y, z);
                if (block != BlockRegistry.Air && which(z, block)) count++;
            }

            return count;
        }

        int wheels = Count((_, block) => CarLab.Materials.IsWheel(block));
        int rightSide = Count((z, block) => z >= body.Size / 2 && !CarLab.Materials.IsWheel(block));
        int leftSide = Count((z, block) => z < body.Size / 2 && !CarLab.Materials.IsWheel(block));

        // Along the street, its face forty centimetres from the car's right side
        var right = new Vector3(-heading.Z, 0f, heading.X);
        streets.AddBody(Wall(body.Position + right * (0.9f + 0.4f + 0.75f), heading));

        Send(streets, car, right * 10f);
        streets.Run(2f);

        Assert.Equal(wheels, Count((_, block) => CarLab.Materials.IsWheel(block)));
        Assert.Equal(4, car.Physics!.Anatomy.WholeWheels);
        Assert.InRange(rightSide - Count((z, block) => z >= body.Size / 2 && !CarLab.Materials.IsWheel(block)), 10, 200);
        Assert.Equal(leftSide, Count((z, block) => z < body.Size / 2 && !CarLab.Materials.IsWheel(block)));
    }

    /// <summary>How deep a knock reaches: not at all below what a car shrugs off, then deeper with the knock, up to a limit; and a car that lands on its wheels takes far more than its sheet metal does</summary>
    [Fact]
    public void AKnockReachesDeeperTheHarderItIs()
    {
        Assert.Equal(0f, Cars.DentOf(5.9f, Touch.Hull));
        Assert.InRange(Cars.DentOf(6f, Touch.Hull), 0.05f, 0.15f);
        Assert.True(Cars.DentOf(12f, Touch.Hull) > Cars.DentOf(6f, Touch.Hull));
        Assert.True(Cars.DentOf(24f, Touch.Hull) > Cars.DentOf(12f, Touch.Hull));
        Assert.Equal(Cars.DentOf(40f, Touch.Hull), Cars.DentOf(400f, Touch.Hull));
        Assert.InRange(Cars.DentOf(400f, Touch.Hull), 0.8f, 1f);

        Assert.Equal(Cars.DentOf(15f, Touch.Hull), Cars.DentOf(15f, Touch.Rubber));
        Assert.Equal(0f, Cars.DentOf(21.9f, Touch.Tread));
        Assert.InRange(Cars.DentOf(22f, Touch.Tread), 0.3f, 0.45f);
        Assert.True(Cars.DentOf(30f, Touch.Tread) < Cars.DentOf(30f, Touch.Hull));
    }

    /// <summary>
    /// A car of the traffic runs into a post it did not see, hard enough to lose a piece of
    /// its nose. With the post gone it is back in traffic before long: a dent is not what
    /// keeps a car off the street.
    /// </summary>
    [Fact]
    public void ADentedCarGoesBackIntoTraffic()
    {
        using var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 80f);
        Vector3 heading = Streets.Heading(car);
        var right = new Vector3(-heading.Z, 0f, heading.X);
        int whole = car.Body.CountSolid();

        var post = new VoxelBody("post", VoxelBody.ChunkSize, 0.25f);
        for (int y = 8; y < 24; y++)
        for (int z = 15; z < 17; z++)
        for (int x = 15; x < 17; x++)
            post.Set(x, y, z, BlockRegistry.Stone);

        post.Position = car.Body.Position + heading * 12f + right * 0.4f;
        streets.AddBody(post);
        streets.Run(2.5f);

        int lost = whole - car.Body.CountSolid();
        Assert.InRange(lost, 1, 250);
        Assert.NotNull(car.Anatomy);
        Assert.True(car.Whole);
        Assert.Equal(4, car.Anatomy!.WholeWheels);

        streets.RemoveBody(post);

        Assert.True(streets.RunUntil(() => car.Route != null, atMost: 30f), $"not back in traffic after 30 s, at {car.Body.Position}, given up {car.GaveUp}");
        Assert.Equal(whole - lost, car.Body.CountSolid());

        Vector3 from = car.Body.Position;
        streets.Run(4f);
        Assert.True(Vector3.Distance(from, car.Body.Position) > 15f);
    }
}
