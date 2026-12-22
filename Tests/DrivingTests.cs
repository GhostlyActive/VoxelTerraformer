using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// The player at the wheel: what the pedals, the wheel and the handbrake do to a car. The car
/// is the same rigid body the traffic's drivers have, so what is tested here is the driver:
/// that the foot down gets it to its top speed and no further, that the wheel is gentle at
/// speed, and that the one pedal is brake and reverse.
/// </summary>
public class CarControlsTests
{
    public static TheoryData<string> Kinds => new(Enum.GetNames<CarKind>());

    private static readonly CarControls FootDown = new(1f, 0f, false);
    private static readonly CarControls OnTheBrake = new(-1f, 0f, false);

    private static (VoxelBody Body, CarPhysics Physics) Standing(CarKind kind = CarKind.Sedan)
    {
        VoxelBody body = CarLab.Car(kind);
        return (body, new CarPhysics(body, CarLab.Anatomy(body), Vector3.Zero));
    }

    /// <summary>Drives frame by frame, as the game does: the hands and feet first, then the car</summary>
    private static void Drive(CarPhysics physics, VoxelBody body, ISolidSpace space, float seconds, CarControls controls, Action? eachFrame = null)
    {
        for (int frame = 0; frame < seconds / CarLab.FrameSeconds; frame++)
        {
            controls.Apply(physics, CarLab.FrameSeconds);
            physics.Advance(space, CarLab.FrameSeconds, CarLab.Gravity);
            physics.Pose(body);
            eachFrame?.Invoke();
        }
    }

    private static float Speed(CarPhysics physics) => Vector3.Dot(physics.Velocity, physics.Forward);

    private static CarLab.Space Downhill(float degrees)
    {
        float fall = MathF.Tan(degrees * MathF.PI / 180f);
        return new CarLab.Space(point => point.Y < -point.X * fall);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void WithTheFootDownACarReachesItsTopSpeedAndHoldsIt(string kind)
    {
        (VoxelBody body, CarPhysics physics) = Standing(Enum.Parse<CarKind>(kind));

        Drive(physics, body, CarLab.Flat, 5f, FootDown);
        Assert.InRange(Speed(physics), 15f, 25f);

        float fastest = 0f;
        float leaning = 1f;
        Drive(physics, body, CarLab.Flat, 9f, FootDown, () =>
        {
            fastest = MathF.Max(fastest, Speed(physics));
            leaning = MathF.Min(leaning, physics.Up.Y);
        });

        Assert.InRange(Speed(physics), CarControls.TopSpeed - 0.5f, CarControls.TopSpeed + 0.5f);
        Assert.True(fastest < CarControls.TopSpeed + 0.5f, $"it got to {fastest} m/s");
        Assert.True(leaning > 0.999f);
        Assert.InRange(physics.Position.Z, -0.3f, 0.3f);
        Assert.Equal(4, physics.WheelsDown);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void TheWheelTurnsTheCarToTheSideItIsTurnedTo(float wheel)
    {
        (VoxelBody body, CarPhysics physics) = Standing();
        Drive(physics, body, CarLab.Flat, 2.5f, FootDown);

        float leaning = 1f;
        Drive(physics, body, CarLab.Flat, 2f, new CarControls(0.35f, wheel, false), () => leaning = MathF.Min(leaning, physics.Up.Y));

        // Right is +Z: a car looking along +X that turns right looks more and more along +Z
        Assert.True(physics.Forward.Z * wheel > 0.6f, $"after two seconds at the wheel it looks along {physics.Forward}");
        Assert.True(leaning > 0.99f);
        Assert.True(Speed(physics) > 8f);
    }

    /// <summary>
    /// At full speed the same key turns the front wheels by a degree or two: the car comes
    /// round in a wide bend, all the way if the key is held, and never leaves its wheels. At
    /// full lock it would be on its roof.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void AtSpeedTheWheelIsGentleAndTheCarStaysOnItsWheels(string kind)
    {
        (VoxelBody body, CarPhysics physics) = Standing(Enum.Parse<CarKind>(kind));
        Drive(physics, body, CarLab.Flat, 10f, FootDown);

        float leaning = 1f;
        float sliding = 0f;
        Drive(physics, body, CarLab.Flat, 5f, new CarControls(1f, 1f, false), () =>
        {
            leaning = MathF.Min(leaning, physics.Up.Y);
            sliding = MathF.Max(sliding, MathF.Abs(Vector3.Dot(physics.Velocity, Vector3.Transform(Vector3.UnitZ, physics.Orientation))));
        });

        Assert.InRange(physics.Steer, 0.01f, 0.06f);
        Assert.True(physics.Forward.Z > 0.9f, $"after five seconds it looks along {physics.Forward}");
        Assert.True(leaning > 0.99f, $"it leaned to {leaning}");
        Assert.True(sliding < 1.5f, $"it slid sideways at {sliding} m/s");
        Assert.True(Speed(physics) > CarControls.TopSpeed - 2f);
    }

    /// <summary>The slower the car, the further the wheels turn, up to full lock at walking pace</summary>
    [Fact]
    public void TheSlowerTheCarTheFurtherTheWheelsTurn()
    {
        float Lock(float seconds)
        {
            (VoxelBody body, CarPhysics physics) = Standing();
            Drive(physics, body, CarLab.Flat, seconds, FootDown);
            Drive(physics, body, CarLab.Flat, 0.5f, new CarControls(1f, 1f, false));
            return physics.Steer;
        }

        float crawling = Lock(0.3f);
        float inTown = Lock(2.5f);
        float flatOut = Lock(10f);

        Assert.InRange(crawling, 0.5f, 0.56f);
        Assert.True(crawling > inTown && inTown > flatOut, $"{crawling}, {inTown}, {flatOut}");
    }

    /// <summary>A key is down or it is not, but the front wheels take a moment to follow: a tap is a nudge, not a jolt</summary>
    [Fact]
    public void TheFrontWheelsFollowTheWheelALittleEachFrame()
    {
        (VoxelBody body, CarPhysics physics) = Standing();

        Drive(physics, body, CarLab.Flat, CarLab.FrameSeconds, new CarControls(0f, 1f, false));
        Assert.InRange(physics.Steer, 0.02f, 0.08f);

        Drive(physics, body, CarLab.Flat, 0.5f, new CarControls(0f, 1f, false));
        Assert.InRange(physics.Steer, 0.5f, 0.56f);
    }

    [Fact]
    public void TheWheelTurnsBackWhenItIsLetGo()
    {
        (VoxelBody body, CarPhysics physics) = Standing();
        Drive(physics, body, CarLab.Flat, 1f, new CarControls(1f, -1f, false));
        Assert.True(physics.Steer < -0.3f);

        Drive(physics, body, CarLab.Flat, 0.5f, FootDown);
        Assert.Equal(0f, physics.Steer);
    }

    /// <summary>
    /// The one pedal: with the car rolling forwards it is the brake, and once the car stands
    /// it is reverse, in which the car does not get fast. And the throttle is the brake while
    /// the car rolls backwards.
    /// </summary>
    [Fact]
    public void TheBrakeStopsTheCarAndThenTakesItBackwards()
    {
        (VoxelBody body, CarPhysics physics) = Standing();
        Drive(physics, body, CarLab.Flat, 10f, FootDown);
        Assert.True(Speed(physics) > 29f);

        float from = physics.Position.X;
        float furthest = from;
        float fastestBack = 0f;
        float leaning = 1f;

        Drive(physics, body, CarLab.Flat, 6f, OnTheBrake, () =>
        {
            furthest = MathF.Max(furthest, physics.Position.X);
            fastestBack = MathF.Min(fastestBack, Speed(physics));
            leaning = MathF.Min(leaning, physics.Up.Y);
        });

        Assert.InRange(furthest - from, 15f, 45f);
        Assert.InRange(fastestBack, -CarControls.ReverseSpeed - 0.3f, -CarControls.ReverseSpeed + 0.3f);
        Assert.True(physics.Position.X < furthest - 5f);
        Assert.True(leaning > 0.97f, $"braking stood it on its nose: {leaning}");

        // Backwards at full reverse, the foot goes down: the brakes stop it within a car's length, far
        // sooner than the engine alone would, and it sets off forwards
        float turnedAt = physics.Position.X;
        float lowest = turnedAt;
        Drive(physics, body, CarLab.Flat, 3f, FootDown, () => lowest = MathF.Min(lowest, physics.Position.X));

        Assert.InRange(turnedAt - lowest, 0.3f, 2.5f);
        Assert.True(Speed(physics) > 5f);
    }

    [Fact]
    public void WithNoFootOnAnythingTheCarRollsOutAndComesToRest()
    {
        (VoxelBody body, CarPhysics physics) = Standing();
        Drive(physics, body, CarLab.Flat, 10f, FootDown);

        // Gently: after two seconds it is still most of the way to its top speed
        Drive(physics, body, CarLab.Flat, 2f, CarControls.None);
        Assert.InRange(Speed(physics), 22f, 28f);

        Drive(physics, body, CarLab.Flat, 20f, CarControls.None);
        Assert.True(physics.Asleep);
        Assert.InRange(physics.Position.Z, -0.5f, 0.5f);
    }

    [Fact]
    public void TheHandbrakeStopsTheCarWhateverTheFootDoes()
    {
        (VoxelBody body, CarPhysics physics) = Standing();
        Drive(physics, body, CarLab.Flat, 6f, FootDown);

        float from = physics.Position.X;
        Drive(physics, body, CarLab.Flat, 4f, new CarControls(1f, 0f, true));

        Assert.True(physics.Asleep);
        Assert.InRange(physics.Position.X - from, 8f, 35f);
    }

    /// <summary>Left by the player a car stands where it is, on a hill too: the handbrake is on</summary>
    [Fact]
    public void ParkedOnAHillACarStaysWhereItIs()
    {
        CarLab.Space hill = Downhill(12f);

        (VoxelBody body, CarPhysics physics) = Standing();
        for (int frame = 0; frame < 90; frame++)
        {
            CarControls.Park(physics);
            physics.Advance(hill, CarLab.FrameSeconds, CarLab.Gravity);
            physics.Pose(body);
        }

        Vector3 settled = physics.Position;
        for (int frame = 0; frame < 300; frame++)
        {
            CarControls.Park(physics);
            physics.Advance(hill, CarLab.FrameSeconds, CarLab.Gravity);
            physics.Pose(body);
        }

        Assert.True(Vector3.Distance(settled, physics.Position) < 0.05f, $"it crept {Vector3.Distance(settled, physics.Position)} m down the hill");
        Assert.True(physics.Asleep);

        // The same hill without the handbrake: the engine alone does not hold a car on it
        (body, physics) = Standing();
        Drive(physics, body, hill, 5f, CarControls.None);
        Assert.True(physics.Position.X > 5f, $"it only rolled {physics.Position.X} m");
    }

    /// <summary>A car that has come to rest is woken by the foot, forwards and backwards, and by nothing else</summary>
    [Fact]
    public void ASleepingCarWakesWhenThePedalIsPressed()
    {
        (VoxelBody body, CarPhysics physics) = Standing();
        Drive(physics, body, CarLab.Flat, 3f, CarControls.None);
        Assert.True(physics.Asleep);

        Drive(physics, body, CarLab.Flat, 1f, new CarControls(0f, 1f, false));
        Assert.True(physics.Asleep);

        Drive(physics, body, CarLab.Flat, 1f, FootDown);
        Assert.False(physics.Asleep);
        Assert.True(Speed(physics) > 3f);
    }

    /// <summary>What a photograph left of a car drives as what it is: the half without the engine does not move for any pedal</summary>
    [Fact]
    public void WithoutAnEngineThePedalDoesNothing()
    {
        VoxelBody body = CarLab.RearHalf();
        var physics = new CarPhysics(body, CarLab.Anatomy(body), Vector3.Zero);
        Drive(physics, body, CarLab.Flat, 2f, CarControls.None);

        Vector3 from = physics.Position;
        Drive(physics, body, CarLab.Flat, 4f, FootDown);

        Assert.True(Vector3.Distance(from, physics.Position) < 0.2f);
    }
}

/// <summary>
/// Taking a car of the city: it leaves the traffic, the player is its driver from then on,
/// and where they leave it, it stays.
/// </summary>
public class DrivingTests
{
    private static (Streets Streets, Car Car, Vector3 Heading) OpenRoad()
    {
        var streets = new Streets(quiet: true);
        streets.Run(5f);

        Car car = streets.Alone(ahead: 90f);
        return (streets, car, Streets.Heading(car));
    }

    [Fact]
    public void TakingTheWheelTakesACarOutOfTraffic()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        float speed = car.Velocity.Length();
        streets.Cars.TakeTheWheel(car);

        Assert.Same(car, streets.Cars.Driven);
        Assert.True(car.Taken);
        Assert.Null(car.Route);
        Assert.True(MathF.Abs(car.Velocity.Length() - speed) < 0.01f);
        Assert.Contains(streets.Left, left => left.Car == car && left.Why == "the player took the wheel");

        // Nobody else drives it: with no foot on anything it rolls out, straight on, and stands
        Vector3 from = car.Body.Position;
        streets.Run(10f);

        // Held back by the engine at about two metres per second squared
        Vector3 rolled = car.Body.Position - from;
        float expected = speed * speed / (2f * 2.1f);

        Assert.Null(car.Route);
        Assert.True(car.Velocity.Length() < 0.3f);
        Assert.InRange(Vector3.Dot(rolled, heading), expected * 0.7f, expected * 1.3f);
        Assert.True((rolled - heading * Vector3.Dot(rolled, heading)).Length() < 0.5f, "it left its line with nobody at the wheel");
        Assert.True(Vector3.Dot(car.Physics!.Forward, heading) > 0.999f);
    }

    [Fact]
    public void ThePlayerDrivesTheCarAndItStaysWhereTheyLeaveIt()
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        streets.Cars.TakeTheWheel(car);
        streets.Cars.Controls = new CarControls(-1f, 0f, true);
        streets.Run(3f);

        Vector3 from = car.Body.Position;
        streets.Cars.Controls = new CarControls(1f, 0f, false);
        streets.Run(3f);

        Assert.True(Vector3.Dot(car.Body.Position - from, heading) > 12f);
        Assert.True(car.Velocity.Length() > 9f);

        streets.Cars.Controls = new CarControls(0f, 0f, true);
        streets.Run(2f);
        streets.Cars.LeaveTheWheel();

        Assert.Null(streets.Cars.Driven);
        Assert.True(car.Taken);

        // The player walks off, out of sight of it, for longer than a car of the traffic may stand before it is taken away
        Vector3 left = car.Body.Position;
        var right = new Vector3(-heading.Z, 0f, heading.X);

        streets.TravelTo(Streets.Player + (Vector3.Dot(left - Streets.Player, right) > 0f ? -right : right) * 110f);
        Assert.True(Vector3.Distance(streets.Where, left) > 100f);
        streets.Run(45f);

        Assert.Contains(car, streets.Cars.All);
        Assert.Contains(car.Body, streets.Standing);
        Assert.Null(car.Route);
        Assert.False(car.GaveUp);
        Assert.True(Vector3.Distance(left, car.Body.Position) < 0.5f, $"it moved {Vector3.Distance(left, car.Body.Position)} m by itself");
    }

    /// <summary>
    /// Traffic stops for the player on foot. At the wheel the player is their car, and where
    /// their eye is, behind and above it, nobody stops for anybody.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrafficStopsForThePlayerOnFootButNotForTheirEyeAtTheWheel(bool atTheWheel)
    {
        (Streets streets, Car car, Vector3 heading) = OpenRoad();
        using Streets closing = streets;

        if (atTheWheel)
        {
            Car far = streets.Cars.All.Where(other => other != car).MaxBy(other => Vector3.Distance(other.Body.Position, car.Body.Position))!;
            streets.Cars.TakeTheWheel(far);
            streets.Cars.Controls = new CarControls(0f, 0f, true);
        }

        var inTheLane = new Vector3(car.Body.Position.X, Roads.Level, car.Body.Position.Z);
        Vector3 there = inTheLane + heading * 35f;
        streets.TravelTo(there);
        streets.Run(8f);

        float past = Vector3.Dot(car.Body.Position - there, heading);

        if (atTheWheel)
        {
            Assert.True(past > 10f, $"it stopped {-past} m short of where the player's eye is");
            Assert.NotNull(car.Route);
        }
        else
        {
            Assert.InRange(past, -12f, -car.HalfLength);
            Assert.True(car.Velocity.Length() < 0.3f);
        }
    }
}
