using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.MathTools;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// Setting a print down on the ground. Here the photograph and the world are told by a rule,
/// level ground up to some height, so that what the footing makes of them can be said exactly:
/// where it finds the print's floors, when it moves the print to meet the world's, and when it
/// leaves it where the hand has it.
/// </summary>
public class FootingTests
{
    private const float TanHalf = 0.45f;
    private const float Depth = 30f;
    private const int Top = 40;

    private static readonly CameraPose Taken = CameraPose.FromLook(new Vector3(10.5f, Top + 1.62f, 5.5f), -Vector3.UnitZ, Vector3.UnitY);

    private static bool LevelGround(Vector3 point) => point.Y < Top;

    private static List<Vector3> Floors() => Footing.RimFloors(Taken, TanHalf, 0.3f, Depth, LevelGround);

    /// <summary>The pose a print is put down in that was carried so far and held so much higher</summary>
    private static CameraPose Held(float higher, float yaw = 0f, float roll = 0f)
    {
        (float sin, float cos) = MathF.SinCos(yaw * MathF.PI / 180f);
        return CameraPose.FromLook(Taken.Position + new Vector3(7f, higher, -20f), new Vector3(sin, 0f, -cos), Vector3.UnitY, roll * MathF.PI / 180f);
    }

    [Fact]
    public void APrintsFloorsAreLookedForAlongTheSidesOfItsFrame()
    {
        List<Vector3> floors = Floors();
        FrustumVolume frame = FrustumVolume.FromPose(Taken, TanHalf, TanHalf, 0.3f, Depth);

        // The ground meets the frame along its two sides and across its lower edge
        Assert.True(floors.Count > 40, $"only {floors.Count} floors");
        Assert.Equal(floors.Count, floors.Distinct().Count());

        Assert.All(floors, floor =>
        {
            Assert.Equal(Top - 0.5f, floor.Y);
            Assert.True(frame.Contains(floor));
            Assert.True(frame.SignedDistance(floor) < 1.5f, $"{floor} lies {frame.SignedDistance(floor)} m inside the frame");
        });

        Assert.Contains(floors, floor => floor.X < Taken.Position.X - 3f);
        Assert.Contains(floors, floor => floor.X > Taken.Position.X + 3f);
    }

    [Theory]
    [InlineData(1f, -1)]
    [InlineData(2f, -2)]
    [InlineData(-1f, 1)]
    [InlineData(-2f, 2)]
    public void HeldABlockOrTwoOffTheGroundItIsSetOnIt(float higher, int expected)
        => Assert.Equal(expected, Footing.Settle(Floors(), Taken, Held(higher), LevelGround));

    [Fact]
    public void AtTheHeightOfTheGroundItStays()
        => Assert.Equal(0, Footing.Settle(Floors(), Taken, Held(0f), LevelGround));

    /// <summary>High above the street, a print held level is meant to go where it is: a bridge, not a street</summary>
    [Theory]
    [InlineData(3f)]
    [InlineData(25f)]
    [InlineData(-3f)]
    public void OutOfReachOfTheGroundItStaysWhereItIsHeld(float higher)
        => Assert.Equal(0, Footing.Settle(Floors(), Taken, Held(higher), LevelGround));

    [Fact]
    public void OverNothingItStays()
        => Assert.Equal(0, Footing.Settle(Floors(), Taken, Held(1f), _ => false));

    /// <summary>Held level but at an angle of its own, its blocks do not land on blocks, but its floors still land on a floor</summary>
    [Fact]
    public void TurnedToAnAngleOfItsOwnItIsSetOnTheGroundAllTheSame()
        => Assert.Equal(-1, Footing.Settle(Floors(), Taken, Held(1f, yaw: 33f), LevelGround));

    /// <summary>
    /// A print laid on its side: what were its floors are walls now. Here they would even fit,
    /// a row of ten blocks that comes to lie exactly one block above the ground, and the print
    /// is still not moved for them.
    /// </summary>
    [Fact]
    public void LaidOnItsSideItHasNoFloorsToStandOn()
    {
        List<Vector3> row = Enumerable.Range(0, 10).Select(i => new Vector3(Taken.Position.X, Top - 0.5f, Taken.Position.Z - 5.5f - i)).ToList();

        CameraPose onItsSide = Held(1f, roll: 90f);
        (Quaternion turn, Vector3 move) = CameraPose.Between(Taken, onItsSide);
        float rowAt = (Vector3.Transform(row[0], turn) + move).Y;
        bool GroundABlockBelowTheRow(Vector3 point) => point.Y < MathF.Floor(rowAt);

        // Upright, such a row a block above the ground is set down on it
        CameraPose upright = Held(1f);
        Assert.Equal(-1, Footing.Settle(row, Taken, upright, LevelGround));

        Assert.Equal(0, Footing.Settle(row, Taken, onItsSide, GroundABlockBelowTheRow));
    }

    /// <summary>
    /// Ground at two heights under the print's rim. A block down, more of its floors meet the
    /// ground than where the hand has it, but not twice as many: it does not clearly belong
    /// there, so it is not moved on a guess.
    /// </summary>
    [Fact]
    public void WhereTheGroundIsAtTwoHeightsItIsNotMovedOnAGuess()
    {
        List<Vector3> floors = Floors();
        CameraPose held = Held(1f);
        float step = held.Position.X + 2f;
        bool Stepped(Vector3 point) => point.Y < (point.X < step ? Top : Top + 1);

        // The floors that would meet the lower ground a block down, and those that meet the higher ground as held
        (Quaternion turn, Vector3 move) = CameraPose.Between(Taken, held);
        int lower = floors.Count(floor => (Vector3.Transform(floor, turn) + move).X < step);
        int higher = floors.Count - lower;
        Assert.True(lower > higher && lower < 2 * higher, $"{lower} floors over the lower ground and {higher} over the higher: this test would test nothing");

        Assert.Equal(0, Footing.Settle(floors, Taken, held, Stepped));
    }

    /// <summary>A few ledges that happen to line up a block lower are no ground to set a print on</summary>
    [Fact]
    public void AHandfulOfBlocksIsNoGround()
    {
        List<Vector3> floors = Floors();
        CameraPose held = Held(1f);
        (Quaternion turn, Vector3 move) = CameraPose.Between(Taken, held);

        // Single blocks, floating where five of the print's floors would be a block further down
        var ledges = floors.Take(5).Select(floor => Vector3.Transform(floor, turn) + move - Vector3.UnitY).ToHashSet();
        bool Ledges(Vector3 point) => ledges.Contains(new Vector3(MathF.Floor(point.X) + 0.5f, MathF.Floor(point.Y) + 0.5f, MathF.Floor(point.Z) + 0.5f));

        Assert.Equal(0, Footing.Settle(floors, Taken, held, Ledges));
    }
}
