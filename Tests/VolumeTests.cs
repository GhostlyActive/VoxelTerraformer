using Raylib_cs;
using System.Numerics;
using VoxelEngine.Config;
using VoxelEngine.Input;
using VoxelEngine.MathTools;
using VoxelEngine.Rendering;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

public class CameraPoseTests
{
    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = 1e-4f)
        => Assert.True(Vector3.Distance(expected, actual) < tolerance, $"expected {expected}, got {actual}");

    [Fact]
    public void AxesFollowTheLook()
    {
        CameraPose pose = CameraPose.FromLook(Vector3.Zero, Vector3.UnitX, Vector3.UnitY);

        AssertNear(Vector3.UnitX, pose.Forward);
        AssertNear(Vector3.UnitY, pose.Up);
        AssertNear(Vector3.UnitZ, pose.Right);
    }

    [Fact]
    public void PositiveRollTurnsTheFrameCounterClockwise()
    {
        CameraPose level = CameraPose.FromLook(Vector3.Zero, new Vector3(1f, -0.3f, 2f), Vector3.UnitY);
        CameraPose rolled = CameraPose.FromLook(Vector3.Zero, new Vector3(1f, -0.3f, 2f), Vector3.UnitY, MathF.PI / 2f);

        AssertNear(level.Forward, rolled.Forward);
        AssertNear(level.Up, rolled.Right);
    }

    [Fact]
    public void BetweenShowsTheSecondPoseWhatTheFirstSaw()
    {
        CameraPose from = CameraPose.FromLook(new Vector3(3f, 50f, -7f), new Vector3(0.4f, -0.5f, 1f), Vector3.UnitY);
        CameraPose to = CameraPose.FromLook(new Vector3(-40f, 62f, 18f), new Vector3(-1f, 0.2f, -0.3f), Vector3.UnitY, 0.7f);
        (Quaternion rotation, Vector3 translation) = CameraPose.Between(from, to);

        var seen = new Vector3(1.5f, -2f, -9f);
        Vector3 moved = Vector3.Transform(from.ToWorld(seen), rotation) + translation;

        AssertNear(to.ToWorld(seen), moved, 1e-3f);
    }
}

public class FrustumVolumeTests
{
    private static FrustumVolume LookingAlongX()
        => FrustumVolume.FromPose(CameraPose.FromLook(Vector3.Zero, Vector3.UnitX, Vector3.UnitY), 1f, 1f, 1f, 10f);

    [Fact]
    public void AheadIsInsideAndBehindIsNot()
    {
        FrustumVolume volume = LookingAlongX();

        Assert.True(volume.Contains(new Vector3(5f, 0f, 0f)));
        Assert.False(volume.Contains(new Vector3(-5f, 0f, 0f)));
        Assert.False(volume.Contains(new Vector3(0.5f, 0f, 0f)));  // before the near face
        Assert.False(volume.Contains(new Vector3(11f, 0f, 0f)));   // past the far face
        Assert.False(volume.Contains(new Vector3(5f, 6f, 0f)));    // above the opening
    }

    [Fact]
    public void DistanceIsToTheNearestFace()
    {
        // At depth 5 the sides of a 90 degree opening are 5 * sin(45 deg) away, nearer than the near and far faces
        Assert.Equal(5f * MathF.Sin(MathF.PI / 4f), LookingAlongX().SignedDistance(new Vector3(5f, 0f, 0f)), 3);
    }

    [Fact]
    public void CoverageIsHalfOnAFace()
        => Assert.Equal(0.5f, LookingAlongX().Coverage(new Vector3(1f, 0f, 0f), 0.125f), 3);

    [Fact]
    public void BoundsHoldEveryCorner()
    {
        FrustumVolume volume = LookingAlongX();

        foreach (Vector3 corner in volume.Corners)
        {
            Assert.InRange(corner.X, volume.Bounds.Min.X - 1e-4f, volume.Bounds.Max.X + 1e-4f);
            Assert.InRange(corner.Y, volume.Bounds.Min.Y - 1e-4f, volume.Bounds.Max.Y + 1e-4f);
        }

        Assert.Equal(10f, volume.Bounds.Max.X, 3);
        Assert.Equal(-10f, volume.Bounds.Min.Y, 3);
    }
}

public class TurnedBodyTests
{
    private static VoxelBody Turned()
    {
        var body = new VoxelBody("piece", size: 32, voxelScale: 1f)
        {
            Position = new Vector3(20f, 60f, -5f),
            Orientation = Quaternion.CreateFromYawPitchRoll(0.6f, 0.35f, -0.2f),
        };

        for (int y = 10; y < 22; y++)
        for (int z = 10; z < 22; z++)
        for (int x = 10; x < 22; x++)
            body.Set(x, y, z, BlockRegistry.Stone);

        return body;
    }

    [Fact]
    public void CoordinatesRoundTrip()
    {
        VoxelBody body = Turned();
        var point = new Vector3(27f, 55f, 3f);

        Assert.True(Vector3.Distance(point, body.ToWorld(body.ToLocal(point))) < 1e-3f);
    }

    [Fact]
    public void TheDrawnMeshSitsWhereTheBodySays()
    {
        VoxelBody body = Turned();
        body.Spin = 0.4f;
        Matrix4x4 model = VoxelBodyRenderer.TransformOf(body);

        foreach (Vector3 local in new[] { Vector3.Zero, new Vector3(32f, 0f, 0f), new Vector3(5f, 17f, 29f) })
        {
            Vector3 drawn = Raymath.Vector3Transform(local, model);
            Assert.True(Vector3.Distance(body.ToWorld(local), drawn) < 1e-3f, $"{local}: {body.ToWorld(local)} vs {drawn}");
        }
    }

    [Fact]
    public void CopyAndCarveSplitTheShapeBetweenThem()
    {
        VoxelBody body = Turned();
        Vector3 inside = body.ToWorld(new Vector3(16f, 16f, 16f));

        // A frustum whose near face runs straight through the middle of the cube
        CameraPose pose = CameraPose.FromLook(inside - new Vector3(2f, 0f, 0.5f), new Vector3(1f, 0f, 0.25f), Vector3.UnitY);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 3f, 3f, 2f, 40f);

        var cells = new List<(Vector3 Point, bool Solid)>();
        for (int y = 10; y < 22; y++)
        for (int z = 10; z < 22; z++)
        for (int x = 10; x < 22; x++)
        for (int cell = 0; cell < SubVoxels.CellCount; cell += 7)
        {
            var sub = new Vector3(cell % 8, cell / 8 % 8, cell / 64) + new Vector3(0.5f);
            Vector3 point = body.ToWorld(new Vector3(x, y, z) + sub * SubVoxels.CellSize);
            cells.Add((point, body.IsSolidAt(point)));
        }

        VoxelBody copy = body.CopyInside(volume)!;
        Assert.NotNull(copy);
        body.CarveInside(volume);

        foreach ((Vector3 point, bool solid) in cells)
        {
            bool rest = body.IsSolidAt(point);
            bool copied = copy.IsSolidAt(point);

            if (!solid)
            {
                Assert.False(rest || copied, $"{point} was air");
                continue;
            }

            Assert.True(rest || copied, $"gap at {point}");
            if (MathF.Abs(volume.SignedDistance(point)) > SubVoxels.CellSize) Assert.False(rest && copied, $"{point} is in both");
        }
    }

    /// <summary>
    /// Beyond the precise reach a voxel on a face goes whole to one side: neither the copy nor
    /// the rest holds a sub-voxel shape, and every cell ends up in exactly one of them.
    /// </summary>
    [Fact]
    public void BeyondThePreciseReachCopyAndCarveSplitWholeVoxels()
    {
        VoxelBody body = Turned();
        Vector3 inside = body.ToWorld(new Vector3(16f, 16f, 16f));

        CameraPose pose = CameraPose.FromLook(inside - new Vector3(2f, 0f, 0.5f), new Vector3(1f, 0f, 0.25f), Vector3.UnitY);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 3f, 3f, 2f, 40f);

        var cells = new List<(Vector3 Point, bool Solid)>();
        for (int y = 10; y < 22; y++)
        for (int z = 10; z < 22; z++)
        for (int x = 10; x < 22; x++)
        for (int cell = 0; cell < SubVoxels.CellCount; cell += 7)
        {
            var sub = new Vector3(cell % 8, cell / 8 % 8, cell / 64) + new Vector3(0.5f);
            Vector3 point = body.ToWorld(new Vector3(x, y, z) + sub * SubVoxels.CellSize);
            cells.Add((point, body.IsSolidAt(point)));
        }

        VoxelBody copy = body.CopyInside(volume, preciseReach: 0f)!;
        body.CarveInside(volume, preciseReach: 0f);

        Assert.Equal(0, copy.RefinementCount);
        Assert.Equal(0, body.RefinementCount);

        foreach ((Vector3 point, bool solid) in cells)
        {
            bool rest = body.IsSolidAt(point);
            bool copied = copy.IsSolidAt(point);

            if (solid) Assert.True(rest ^ copied, $"{point} is in {(rest ? "both" : "neither")}");
            else Assert.False(rest || copied, $"{point} was air");
        }
    }

    [Fact]
    public void ACopyIsCutDownToWhatItHolds()
    {
        var body = new VoxelBody("big", size: 64, voxelScale: 1f)
        {
            Position = new Vector3(0f, 80f, 0f),
            Orientation = Quaternion.CreateFromYawPitchRoll(0.4f, 0.1f, 0.2f),
        };
        for (int y = 40; y < 52; y++)
        for (int z = 40; z < 52; z++)
        for (int x = 40; x < 52; x++)
            body.Set(x, y, z, BlockRegistry.Stone);
        body.Set(1, 1, 1, BlockRegistry.Stone); // across the grid, where only the full size reaches

        Vector3 inside = body.ToWorld(new Vector3(46f, 46f, 46f));
        Vector3 along = body.DirectionToWorld(Vector3.UnitX);
        VoxelBody copy = body.CopyInside(FrustumVolume.FromPose(CameraPose.FromLook(inside - along * 3f, along, Vector3.UnitY), 0.3f, 0.3f, 2f, 4f))!;

        Assert.NotNull(copy);
        Assert.Equal(32, copy.Size);
        Assert.True(copy.IsSolidAt(inside));
        Assert.False(copy.IsSolidAt(body.ToWorld(new Vector3(1.5f, 1.5f, 1.5f))));
    }

    [Fact]
    public void TheExactBoxTestMissesNothingADenseSampleFinds()
    {
        VoxelBody body = Turned();

        // Half-filled voxels, so the sub-voxel path is part of it
        byte[] lowerHalf = SubVoxels.NewEmpty();
        for (int sz = 0; sz < SubVoxels.Divisions; sz++)
        for (int sy = 0; sy < SubVoxels.Divisions / 2; sy++)
        for (int sx = 0; sx < SubVoxels.Divisions; sx++)
            SubVoxels.Set(lowerHalf, sx, sy, sz, 255f);
        for (int x = 10; x < 22; x++)
            body.SetRefinement(x, 21, 15, lowerHalf);

        var random = new Random(11);
        var half = new Vector3(0.3f, 0.9f, 0.3f);

        for (int trial = 0; trial < 300; trial++)
        {
            Vector3 center = body.ToWorld(new Vector3(9f, 9f, 9f) + new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) * 14f);
            var box = new BoundingBox(center - half, center + half);

            bool sampled = false;
            for (float y = box.Min.Y + 0.025f; y < box.Max.Y && !sampled; y += 0.05f)
            for (float z = box.Min.Z + 0.025f; z < box.Max.Z && !sampled; z += 0.05f)
            for (float x = box.Min.X + 0.025f; x < box.Max.X && !sampled; x += 0.05f)
                sampled = body.IsSolidAt(new Vector3(x, y, z));

            if (sampled) Assert.True(body.OverlapsBox(box), $"box at {center} holds solid samples but was reported clear");
        }
    }

    [Fact]
    public void BoxesTouchTheTurnedShapeNotItsGrid()
    {
        VoxelBody body = Turned();
        Vector3 center = body.ToWorld(new Vector3(16f, 16f, 16f));
        Vector3 halfBox = new(0.3f, 0.9f, 0.3f);

        Assert.True(body.OverlapsBox(new BoundingBox(center - halfBox, center + halfBox)));

        // Inside the grid but outside the stone: a corner of the grid the cube does not fill
        Vector3 emptyCorner = body.ToWorld(new Vector3(2f, 2f, 2f));
        Assert.False(body.OverlapsBox(new BoundingBox(emptyCorner - halfBox, emptyCorner + halfBox)));

        Vector3 far = center + new Vector3(100f, 0f, 0f);
        Assert.False(body.OverlapsBox(new BoundingBox(far - halfBox, far + halfBox)));
    }
}

public class WorldVolumeTests
{
    private const int Ground = 40;

    private sealed class FlatGenerator : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < Ground; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockRegistry.Terrain;
        }
    }

    private static VoxelWorld Flat()
    {
        var world = new VoxelWorld(null, new FlatGenerator(), viewDistanceChunks: 3, worldHeight: 64);
        world.EnsureAround(new Vector3(16f, Ground, 16f), 2);
        return world;
    }

    /// <summary>Standing on the ground and looking down at it at an angle</summary>
    private static FrustumVolume DownAtTheGround()
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(10f, Ground + 1.6f, 10f), new Vector3(1f, -0.8f, 0.6f), Vector3.UnitY);
        return FrustumVolume.FromPose(pose, 0.4f, 0.4f, 0.3f, 16f);
    }

    private static bool WorldSolid(VoxelWorld world, Vector3 point)
        => world.GetSubVoxel(
            (int)MathF.Floor(point.X * SubVoxels.Divisions),
            (int)MathF.Floor(point.Y * SubVoxels.Divisions),
            (int)MathF.Floor(point.Z * SubVoxels.Divisions)) != 0;

    private static IEnumerable<Vector3> GroundSamples(FrustumVolume volume)
    {
        var random = new Random(3);
        for (int i = 0; i < 4000; i++)
        {
            var point = new Vector3(
                volume.Bounds.Min.X + random.NextSingle() * (volume.Bounds.Max.X - volume.Bounds.Min.X),
                Ground - 6f + random.NextSingle() * 5.9f,
                volume.Bounds.Min.Z + random.NextSingle() * (volume.Bounds.Max.Z - volume.Bounds.Min.Z));

            yield return point;
        }
    }

    [Fact]
    public void ACopyHoldsTheGroundInsideAndNothingOutside()
    {
        using VoxelWorld world = Flat();
        FrustumVolume volume = DownAtTheGround();

        VoxelBody piece = world.CopyInside(volume, "photo")!;
        Assert.NotNull(piece);
        Assert.True(piece.WorldShade);

        foreach (Vector3 point in GroundSamples(volume))
        {
            float distance = volume.SignedDistance(point);
            if (distance > 0.2f) Assert.True(piece.IsSolidAt(point), $"{point} is inside but missing");
            if (distance < -0.2f) Assert.False(piece.IsSolidAt(point), $"{point} is outside but copied");
        }

        Assert.False(piece.IsSolidAt(volume.Pose.ToWorld(new Vector3(0f, 0f, -1f)))); // the air above the ground
    }

    [Fact]
    public void PuttingThePieceBackLeavesNoGap()
    {
        using VoxelWorld world = Flat();
        FrustumVolume volume = DownAtTheGround();

        VoxelBody piece = world.CopyInside(volume, "photo")!;
        Assert.True(world.CarveInside(volume));

        foreach (Vector3 point in GroundSamples(volume))
        {
            bool inWorld = WorldSolid(world, point);
            bool inPiece = piece.IsSolidAt(point);

            Assert.True(inWorld || inPiece, $"gap at {point}");
            if (MathF.Abs(volume.SignedDistance(point)) > 0.2f) Assert.False(inWorld && inPiece, $"{point} is in both");
        }
    }

    [Fact]
    public void BeyondThePreciseReachTheGroundIsTakenInWholeBlocks()
    {
        using VoxelWorld world = Flat();
        FrustumVolume volume = DownAtTheGround();

        VoxelBody piece = world.CopyInside(volume, "photo", preciseReach: 0f)!;
        Assert.Equal(0, piece.RefinementCount);

        // A block comes along whole when its centre lies inside, and stays behind whole otherwise
        foreach (Vector3 point in GroundSamples(volume))
        {
            Vector3 center = new Vector3(MathF.Floor(point.X), MathF.Floor(point.Y), MathF.Floor(point.Z)) + new Vector3(0.5f);
            Assert.Equal(volume.SignedDistance(center) > 0f, piece.IsSolidAt(point));
        }
    }

    [Fact]
    public void BeyondThePreciseReachPuttingThePieceBackLeavesNeitherGapNorOverlap()
    {
        using VoxelWorld world = Flat();
        FrustumVolume volume = DownAtTheGround();

        VoxelBody piece = world.CopyInside(volume, "photo", preciseReach: 0f)!;
        Assert.True(world.CarveInside(volume, preciseReach: 0f));

        foreach (Vector3 point in GroundSamples(volume))
            Assert.True(WorldSolid(world, point) ^ piece.IsSolidAt(point), $"{point} is in both or in neither");
    }

    [Fact]
    public void OnlyBlocksWithinThePreciseReachAreCutFinely()
    {
        using VoxelWorld world = Flat();
        FrustumVolume volume = DownAtTheGround();
        const float reach = 5f;

        VoxelBody piece = world.CopyInside(volume, "photo", reach)!;

        Assert.True(piece.RefinementCount > 0, "nothing near the eye was cut finely");
        foreach (int index in piece.Refinements.Keys)
        {
            (int x, int y, int z) = piece.Coordinates(index);
            Vector3 center = piece.ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
            Assert.True(Vector3.Distance(center, volume.Pose.Position) <= reach + 1e-3f, $"the block at {center} was cut finely beyond the reach");
        }
    }
}

public class BodyCollisionTests
{
    private const int Ground = 40;

    private sealed class FlatGenerator : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < Ground; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockRegistry.Terrain;
        }
    }

    [Fact]
    public void APlayerLandsOnATiltedBodyAboveTheGround()
    {
        using var world = new VoxelWorld(null, new FlatGenerator(), viewDistanceChunks: 2, worldHeight: 64);
        world.EnsureAround(new Vector3(16f, Ground, 16f), 1);

        // A slab four voxels thick, its top at about y = 52, tilted by ten degrees
        var slab = new VoxelBody("slab", size: 32, voxelScale: 1f)
        {
            Position = new Vector3(16f, 64f, 16f),
            Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 10f * MathF.PI / 180f),
        };
        for (int y = 0; y < 4; y++)
        for (int z = 4; z < 28; z++)
        for (int x = 4; x < 28; x++)
            slab.Set(x, y, z, BlockRegistry.Stone);

        var player = new PlayerController(new Vector3(16f, 60f, 16f), new EngineSettings(), new TerrainSettings())
        {
            ExtraSolid = slab.OverlapsBox,
        };

        for (int frame = 0; frame < 150; frame++)
            player.Step(world, PlayerInput.None, 0.016f);

        Assert.True(player.IsGrounded);
        Assert.InRange(player.Position.Y, 50f, 54f);
        Assert.False(slab.OverlapsBox(player.Bounds));
    }

    /// <summary>A slab four voxels thick rising along +z at <paramref name="degrees"/>, its middle about eight metres above the ground</summary>
    private static VoxelBody Ramp(float degrees)
    {
        var ramp = new VoxelBody("ramp", size: 32, voxelScale: 1f)
        {
            Position = new Vector3(16f, 60f, 16f),
            Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -degrees * MathF.PI / 180f),
        };
        for (int y = 0; y < 4; y++)
        for (int z = 1; z < 31; z++)
        for (int x = 1; x < 31; x++)
            ramp.Set(x, y, z, BlockRegistry.Stone);

        return ramp;
    }

    private static PlayerController Landed(VoxelWorld world, VoxelBody ramp, Vector3 start, float stepHeight)
    {
        var player = new PlayerController(start, new EngineSettings(), new TerrainSettings())
        {
            ExtraSolid = ramp.OverlapsBox,
            StepHeight = stepHeight,
        };

        for (int frame = 0; frame < 90; frame++)
            player.Step(world, PlayerInput.None, 0.016f);

        return player;
    }

    private static VoxelWorld FlatWorld()
    {
        var world = new VoxelWorld(null, new FlatGenerator(), viewDistanceChunks: 2, worldHeight: 64);
        world.EnsureAround(new Vector3(16f, Ground, 16f), 1);
        return world;
    }

    private static readonly PlayerInput Forward = PlayerInput.None with { Move = new Vector2(0f, 1f) };

    [Fact]
    public void WalkingUpARampClimbsItAtItsIncline()
    {
        using VoxelWorld world = FlatWorld();
        PlayerController player = Landed(world, Ramp(15f), new Vector3(16f, 52f, 12f), stepHeight: 0.55f);
        Assert.True(player.IsGrounded);

        Vector3 start = player.Position;
        player.PointAt(start + new Vector3(0f, 1.62f, 10f));
        for (int frame = 0; frame < 45; frame++)
            player.Step(world, Forward, 0.016f);

        float walked = player.Position.Z - start.Z;
        float climbed = player.Position.Y - start.Y;

        Assert.True(walked > 3f, $"walked only {walked} m");
        Assert.InRange(climbed / walked, 0.2f, 0.33f); // tan 15 degrees = 0.27
        Assert.True(player.IsGrounded);
    }

    [Fact]
    public void WithoutAStepHeightTheRampIsAWall()
    {
        using VoxelWorld world = FlatWorld();
        PlayerController player = Landed(world, Ramp(15f), new Vector3(16f, 52f, 12f), stepHeight: 0f);

        Vector3 start = player.Position;
        player.PointAt(start + new Vector3(0f, 1.62f, 10f));
        for (int frame = 0; frame < 45; frame++)
            player.Step(world, Forward, 0.016f);

        Assert.True(player.Position.Z - start.Z < 0.5f);
    }

    [Fact]
    public void WalkingDownARampKeepsTheFeetOnIt()
    {
        using VoxelWorld world = FlatWorld();
        PlayerController player = Landed(world, Ramp(20f), new Vector3(16f, 58f, 24f), stepHeight: 0.55f);
        Assert.True(player.IsGrounded);

        Vector3 start = player.Position;
        player.PointAt(start + new Vector3(0f, 1.62f, -10f));

        int airborne = 0;
        for (int frame = 0; frame < 45; frame++)
        {
            player.Step(world, Forward, 0.016f);
            if (!player.IsGrounded) airborne++;
        }

        Assert.True(start.Y - player.Position.Y > 1f);
        Assert.Equal(0, airborne);
    }

    private sealed class StepGenerator : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
            {
                int top = coord.X * Chunk.Size + x >= 20 ? Ground + 1 : Ground;
                for (int y = 0; y < top; y++)
                    blocks[Chunk.Index(x, y, z)] = BlockRegistry.Terrain;
            }
        }
    }

    [Fact]
    public void AWholeBlockStillTakesAJump()
    {
        using var world = new VoxelWorld(null, new StepGenerator(), viewDistanceChunks: 2, worldHeight: 64);
        world.EnsureAround(new Vector3(16f, Ground, 16f), 1);

        var player = new PlayerController(new Vector3(16f, Ground + 0.01f, 16f), new EngineSettings(), new TerrainSettings())
        {
            StepHeight = 0.55f,
        };
        player.Step(world, PlayerInput.None, 0.016f);
        player.PointAt(player.Position + new Vector3(10f, 1.62f, 0f));

        for (int frame = 0; frame < 60; frame++)
            player.Step(world, Forward, 0.016f);

        Assert.True(player.Position.X < 20f);
        Assert.True(player.Position.Y < Ground + 0.1f);
    }
}
