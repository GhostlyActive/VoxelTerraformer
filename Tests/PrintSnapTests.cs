using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.MathTools;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// Putting a print down straight. The hand that holds it is never exact, and what the player
/// means is nearly always the straight thing next to what they hold: the street carried on
/// level, the wall stood upright. These are the cases in which the print is straightened, how
/// far, and the ones in which it is left alone.
/// </summary>
public class PrintSnapTests
{
    private const float Degrees = MathF.PI / 180f;

    /// <summary>A pose looking round from north by a yaw towards the east, up by a pitch, the frame rolled</summary>
    private static CameraPose Looking(Vector3 from, float yaw, float pitch = 0f, float roll = 0f)
    {
        (float sinYaw, float cosYaw) = MathF.SinCos(yaw * Degrees);
        (float sinPitch, float cosPitch) = MathF.SinCos(pitch * Degrees);

        return CameraPose.FromLook(from, new Vector3(sinYaw * cosPitch, sinPitch, -cosYaw * cosPitch), Vector3.UnitY, roll * Degrees);
    }

    private static float Angle(Quaternion turn) => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(turn.W)));

    private static void AssertWholeBlocks(Vector3 move)
    {
        Assert.Equal(MathF.Round(move.X), move.X, 3);
        Assert.Equal(MathF.Round(move.Y), move.Y, 3);
        Assert.Equal(MathF.Round(move.Z), move.Z, 3);
    }

    [Fact]
    public void AHandThatIsNearlyStraightPutsThePrintDownStraight()
    {
        CameraPose taken = Looking(new Vector3(10.2f, 41.62f, 5.7f), yaw: 0f, pitch: -5f);
        CameraPose held = Looking(new Vector3(14.5f, 41.9f, -20.3f), yaw: 3f, pitch: -9f, roll: 2f);

        CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);
        (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

        // No turn at all is left, and the move is the one in whole blocks nearest to the hand's
        Assert.Equal(Snap.Square, snap);
        Assert.True(Angle(turn) < 1e-3f);
        Assert.Equal(new Vector3(4f, 0f, -26f), new Vector3(MathF.Round(move.X, 3), MathF.Round(move.Y, 3), MathF.Round(move.Z, 3)));
    }

    [Theory]
    [InlineData(84f)]
    [InlineData(96f)]
    [InlineData(-93f)]
    [InlineData(175f)]
    public void NearlyAQuarterTurnIsAQuarterTurn(float yaw)
    {
        CameraPose taken = Looking(new Vector3(3.4f, 41.62f, 8.1f), yaw: 10f, pitch: -4f);
        CameraPose held = Looking(new Vector3(-12.7f, 42.1f, 30.6f), yaw: 10f + yaw, pitch: 2f);

        CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);
        (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

        Assert.Equal(Snap.Square, snap);
        AssertWholeBlocks(move);

        // Up stays up, and north goes to one of the four directions of the grid
        Vector3 up = Vector3.Transform(Vector3.UnitY, turn);
        Vector3 north = Vector3.Transform(-Vector3.UnitZ, turn);
        Assert.Equal(1f, up.Y, 4);
        Assert.Equal(1f, MathF.Max(MathF.Abs(north.X), MathF.Abs(north.Z)), 4);

        // And every block lands on a block
        foreach (Vector3 block in new[] { new Vector3(7f, 40f, -3f), new Vector3(-20f, 12f, 55f) })
        {
            Vector3 landed = Vector3.Transform(block, turn) + move;
            AssertWholeBlocks(landed);
        }
    }

    /// <summary>A street stood up as a wall is as deliberate as one laid flat, and a hand as inexact: the print turned on its side is straightened too</summary>
    [Fact]
    public void APrintTurnedOnItsSideStandsUpright()
    {
        CameraPose taken = Looking(new Vector3(0.5f, 41.62f, 0.5f), yaw: 0f);
        CameraPose held = Looking(new Vector3(5.2f, 44.3f, -9.8f), yaw: 2f, pitch: 3f, roll: 86f);

        CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);
        (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

        Assert.Equal(Snap.Square, snap);
        AssertWholeBlocks(move);

        // What was up now points exactly sideways
        Vector3 up = Vector3.Transform(Vector3.UnitY, turn);
        Assert.Equal(0f, up.Y, 4);
        Assert.Equal(1f, MathF.Abs(up.X), 4);
    }

    [Fact]
    public void HeldLevelAtAnAngleOfItsOwnItIsStoodUprightAtThatAngle()
    {
        CameraPose taken = Looking(new Vector3(10.2f, 41.62f, 5.7f), yaw: 0f, pitch: -5f);
        CameraPose held = Looking(new Vector3(14.5f, 43.8f, -20.3f), yaw: 40f, pitch: -11f, roll: 3f);

        CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);
        (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

        Assert.Equal(Snap.Level, snap);

        // Upright, turned about as far as the hand turned it, and on the height of whole blocks
        Assert.Equal(1f, Vector3.Transform(Vector3.UnitY, turn).Y, 4);
        Assert.InRange(Angle(turn) / Degrees, 37f, 43f);
        Assert.Equal(MathF.Round(move.Y), move.Y, 3);

        // Where it is held is where it goes, but for the height
        Assert.Equal(held.Position.X, put.Position.X, 3);
        Assert.Equal(held.Position.Z, put.Position.Z, 3);
        Assert.InRange(put.Position.Y - held.Position.Y, -0.5f, 0.5f);
    }

    [Theory]
    [InlineData(40f, -30f, 0f)]
    [InlineData(0f, 25f, 0f)]
    [InlineData(3f, 0f, 40f)]
    public void HeldAnythingButStraightItIsLeftAsItIs(float yaw, float pitch, float roll)
    {
        CameraPose taken = Looking(new Vector3(10.2f, 41.62f, 5.7f), yaw: 0f);
        CameraPose held = Looking(new Vector3(14.5f, 43.8f, -20.3f), yaw, pitch, roll);

        CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);

        Assert.Equal(Snap.Free, snap);
        Assert.Equal(held, put);
    }

    /// <summary>The straightened pose, held, is already straight: straightening it again changes nothing</summary>
    [Fact]
    public void StraightIsStraight()
    {
        CameraPose taken = Looking(new Vector3(10.2f, 41.62f, 5.7f), yaw: 20f, pitch: -5f);

        foreach (CameraPose held in new[]
                 {
                     Looking(new Vector3(14.5f, 41.9f, -20.3f), yaw: 24f, pitch: -9f, roll: 2f),
                     Looking(new Vector3(-3.5f, 47.2f, 12.1f), yaw: 71f, pitch: 4f),
                 })
        {
            CameraPose once = PrintSnap.Apply(taken, held, out Snap first);
            CameraPose twice = PrintSnap.Apply(taken, once, out Snap second);

            Assert.NotEqual(Snap.Free, first);
            Assert.Equal(first, second);
            Assert.True(Vector3.Distance(once.Position, twice.Position) < 1e-3f);
            Assert.True(Angle(once.Rotation * Quaternion.Conjugate(twice.Rotation)) < 1e-3f);
        }
    }

    // --- Moving a print that lies in the world, block by block ---

    [Fact]
    public void LeftRightUpAndAwayAreTheGridsAxesAsTheViewerSeesThem()
    {
        // Looking north, east, and straight down with the head to the north
        Assert.Equal((Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ), PrintSnap.AxesSeenBy(Looking(Vector3.Zero, yaw: 0f)));
        Assert.Equal((Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX), PrintSnap.AxesSeenBy(Looking(Vector3.Zero, yaw: 90f)));
        Assert.Equal((Vector3.UnitX, -Vector3.UnitZ, -Vector3.UnitY), PrintSnap.AxesSeenBy(CameraPose.FromLook(Vector3.Zero, -Vector3.UnitY, -Vector3.UnitZ)));

        // A little off does not change them
        Assert.Equal((Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ), PrintSnap.AxesSeenBy(Looking(Vector3.Zero, yaw: 20f, pitch: -25f, roll: 10f)));
    }

    /// <summary>
    /// Whichever way the viewer looks, half down, half round, head tilted: the three are three
    /// different axes, each pointing the viewer's way, so no direction is ever out of reach
    /// </summary>
    [Fact]
    public void WhicheverWayTheViewerLooksEveryDirectionCanBeReached()
    {
        var random = new Random(77);

        for (int i = 0; i < 2000; i++)
        {
            CameraPose viewer = Looking(Vector3.Zero, random.NextSingle() * 360f, random.NextSingle() * 178f - 89f, random.NextSingle() * 360f);
            (Vector3 right, Vector3 up, Vector3 away) = PrintSnap.AxesSeenBy(viewer);

            foreach (Vector3 axis in new[] { right, up, away })
                Assert.Equal(1f, MathF.Abs(axis.X) + MathF.Abs(axis.Y) + MathF.Abs(axis.Z));

            Assert.Equal(0f, Vector3.Dot(right, up));
            Assert.Equal(0f, Vector3.Dot(right, away));
            Assert.Equal(0f, Vector3.Dot(up, away));

            Assert.True(Vector3.Dot(right, viewer.Right) > 0.57f);
            Assert.True(Vector3.Dot(up, viewer.Up) >= 0f);
            Assert.True(Vector3.Dot(away, viewer.Forward) >= 0f);
        }
    }

    /// <summary>
    /// A print can be moved as long as the ground it lies in is sure to be loaded still: chunks
    /// are dropped two further out than they are loaded, so within two chunks of where the
    /// player stood nothing has gone. Chunks, not metres: a step across a border counts as one.
    /// </summary>
    [Fact]
    public void APrintCanBeMovedWhileThePlayerIsWithinTwoChunksOfWhereTheyStood()
    {
        var stood = new Vector3(10f, 40f, 10f);

        Assert.True(InstantCameraGame.StillLoaded(stood, stood));
        Assert.True(InstantCameraGame.StillLoaded(stood, new Vector3(31f, 90f, 0.5f)));
        Assert.True(InstantCameraGame.StillLoaded(stood, new Vector3(64f + 31f, 40f, 10f)));
        Assert.True(InstantCameraGame.StillLoaded(stood, new Vector3(10f, 40f, -33f)));
        Assert.False(InstantCameraGame.StillLoaded(stood, new Vector3(96f, 40f, 10f)));
        Assert.False(InstantCameraGame.StillLoaded(stood, new Vector3(64f, 40f, 32f)));
        Assert.False(InstantCameraGame.StillLoaded(stood, new Vector3(10f, 40f, -65f)));

        // Just across the line where the coordinates change sign is the next chunk, not the same one
        Assert.False(InstantCameraGame.StillLoaded(new Vector3(-0.5f, 40f, 0f), new Vector3(64.5f, 40f, 0f)));
        Assert.True(InstantCameraGame.StillLoaded(new Vector3(-0.5f, 40f, 0f), new Vector3(63.5f, 40f, 0f)));
    }

    /// <summary>
    /// A thousand hands, each a few degrees and a few centimetres off some straight way of
    /// holding the print: every one is straightened to a turn that keeps the grid on the grid,
    /// never by more than the few degrees it was off, nor moved by more than a block.
    /// </summary>
    [Fact]
    public void StraighteningNeverMovesThePrintFar()
    {
        var random = new Random(4242);
        float Off(float most) => (random.NextSingle() * 2f - 1f) * most;

        for (int i = 0; i < 1000; i++)
        {
            CameraPose taken = Looking(new Vector3(Off(50f), 41.62f, Off(50f)), yaw: Off(180f), pitch: Off(30f));

            // Turned on from there by quarter turns, and then a little off
            float quarter = random.Next(4) * 90f;
            float side = random.Next(4) * 90f;
            Quaternion straight = Quaternion.CreateFromAxisAngle(Vector3.UnitY, quarter * Degrees) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side * Degrees);
            Vector3 axis = Vector3.Normalize(new Vector3(Off(1f), Off(1f), Off(1f)) + new Vector3(0.01f));
            Quaternion off = Quaternion.CreateFromAxisAngle(axis, random.NextSingle() * 10f * Degrees);

            var held = new CameraPose(new Vector3(Off(80f), 41.62f + Off(20f), Off(80f)), Quaternion.Normalize(off * straight * taken.Rotation));
            CameraPose put = PrintSnap.Apply(taken, held, out Snap snap);
            (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

            Assert.Equal(Snap.Square, snap);
            AssertWholeBlocks(move);
            AssertWholeBlocks(Vector3.Transform(new Vector3(3f, -7f, 11f), turn));

            Assert.True(Angle(put.Rotation * Quaternion.Conjugate(held.Rotation)) <= PrintSnap.Within + 1e-3f);

            // The eye may end up further off than a block: a turn about the far-off place the
            // picture was taken moves it. What the print shows is moved by no more than a block.
            (Quaternion heldTurn, Vector3 heldMove) = CameraPose.Between(taken, held);
            Vector3 corner = taken.Position;
            Vector3 asHeld = Vector3.Transform(corner, heldTurn) + heldMove;
            Vector3 asPut = Vector3.Transform(corner, turn) + move;
            Assert.True(Vector3.Distance(asHeld, asPut) < 0.87f, $"what stood at the eye lands {Vector3.Distance(asHeld, asPut)} m from where it was held");
        }
    }
}
