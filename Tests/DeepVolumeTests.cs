using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// Volumes that reach across many chunks. Out there whole rows are copied and cleared at once,
/// and a slab or sub-chunk of nothing but one block never gets an array. A world with a pattern
/// in every direction shows whether each block still ends up where it belongs.
/// </summary>
public class DeepVolumeTests
{
    private const int Height = 96;
    private const float Reach = 30f;

    /// <summary>A voxel whose centre is this far from every face is whole on one side of it</summary>
    private const float Clear = 0.9f;

    /// <summary>
    /// A slab of rock, rolling ground of two materials on it, and single blocks scattered through
    /// the air. The rock is one block throughout, or with <c>mixedRock</c> two of them in turn.
    /// </summary>
    private sealed class PatternGenerator : ITerrainGenerator
    {
        private readonly bool _mixedRock;

        public PatternGenerator(bool mixedRock = false) => _mixedRock = mixedRock;

        public static byte BlockAt(int x, int y, int z, bool mixedRock = false)
        {
            if (y < 0 || y >= Height) return BlockRegistry.Air;
            if (y < 32) return mixedRock && Mod(x + y + z, 3) == 0 ? BlockRegistry.Terrain : BlockRegistry.Stone;

            int ground = 40 + Mod(x * 7 + z * 13, 9);
            if (y < ground) return Mod(x + y + z, 3) == 0 ? BlockRegistry.Stone : BlockRegistry.Terrain;

            return y is >= 52 and < 60 && Mod(x * 3 + y * 5 + z * 7, 11) == 0 ? BlockRegistry.Stone : BlockRegistry.Air;
        }

        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < worldHeight; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockAt(coord.X * Chunk.Size + x, y, coord.Z * Chunk.Size + z, _mixedRock);
        }

        private static int Mod(int value, int divisor) => (value % divisor + divisor) % divisor;
    }

    private static VoxelWorld Patterned(bool mixedRock = false)
    {
        var world = new VoxelWorld(null, new PatternGenerator(mixedRock), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(new Vector3(16f, 48f, 16f), 4);
        return world;
    }

    /// <summary>From above the ground on the negative side of the map, ninety metres across it and down into the rock</summary>
    private static FrustumVolume AcrossTheMap()
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(-20.3f, 55.4f, -31.7f), new Vector3(1f, -0.22f, 0.45f), Vector3.UnitY, 0.2f);
        return FrustumVolume.FromPose(pose, 0.45f, 0.45f, 0.3f, 90f);
    }

    /// <summary>Straight down from high above the map: the middle of the view takes whole slabs</summary>
    private static FrustumVolume StraightDown()
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(16f, 120f, 16f), new Vector3(0.02f, -1f, 0.03f), Vector3.UnitZ);
        return FrustumVolume.FromPose(pose, 0.9f, 0.9f, 0.3f, 130f);
    }

    private static IEnumerable<(int X, int Y, int Z)> Voxels(FrustumVolume volume, int count, int seed)
    {
        var random = new Random(seed);
        Vector3 min = volume.Bounds.Min;
        Vector3 size = volume.Bounds.Max - min;

        for (int i = 0; i < count; i++)
            yield return (
                (int)MathF.Floor(min.X + random.NextSingle() * size.X),
                random.Next(Height),
                (int)MathF.Floor(min.Z + random.NextSingle() * size.Z));
    }

    private static Vector3 Centre((int X, int Y, int Z) voxel) => new(voxel.X + 0.5f, voxel.Y + 0.5f, voxel.Z + 0.5f);

    /// <summary>Whether a voxel belongs to the inside of a volume, where that is certain; null close to a finely cut face</summary>
    private static bool? Inside(FrustumVolume volume, Vector3 centre, float reach, float scale = 1f)
    {
        float distance = volume.SignedDistance(centre);

        if (distance > Clear * scale) return true;
        if (distance < -Clear * scale) return false;

        // Further out than the reach the voxel goes whole to the side its centre is on
        bool beyond = Vector3.Distance(centre, volume.Pose.Position) > reach + 0.01f;
        return beyond && MathF.Abs(distance) > 0.01f ? distance > 0f : null;
    }

    private static int BlockIn(VoxelBody body, Vector3 worldPoint)
    {
        Vector3 local = body.ToLocal(worldPoint);
        return body.Get((int)MathF.Floor(local.X), (int)MathF.Floor(local.Y), (int)MathF.Floor(local.Z));
    }

    [Fact]
    public void ASlabOfTheWorldIsACubeLikeASubChunkOfABody()
    {
        // Rows are copied straight between the two, which only works while their layout is the same
        Assert.Equal(Chunk.Size, Chunk.SlabHeight);
        Assert.Equal(Chunk.Size, VoxelBody.ChunkSize);
    }

    [Fact]
    public void ADeepCopyHoldsEveryBlockInsideWhereItBelongs()
    {
        using VoxelWorld world = Patterned();
        FrustumVolume volume = AcrossTheMap();

        VoxelBody piece = world.CopyInside(volume, "photo", Reach)!;
        Assert.NotNull(piece);

        int inside = 0;
        foreach ((int X, int Y, int Z) voxel in Voxels(volume, 40_000, seed: 5))
        {
            Vector3 centre = Centre(voxel);
            bool? expected = Inside(volume, centre, Reach);
            if (expected == null) continue;

            int block = expected.Value ? PatternGenerator.BlockAt(voxel.X, voxel.Y, voxel.Z) : BlockRegistry.Air;
            Assert.True(block == BlockIn(piece, centre), $"{voxel}: expected block {block}, the piece has {BlockIn(piece, centre)}");
            if (expected.Value && block != BlockRegistry.Air) inside++;
        }

        Assert.True(inside > 2000, $"only {inside} of the samples were solid and inside");
    }

    [Fact]
    public void ADeepCarveTakesEveryBlockInsideAndNoOther()
    {
        using VoxelWorld world = Patterned();
        FrustumVolume volume = AcrossTheMap();

        Assert.True(world.CarveInside(volume, Reach));

        foreach ((int X, int Y, int Z) voxel in Voxels(volume, 40_000, seed: 6))
        {
            bool? inside = Inside(volume, Centre(voxel), Reach);
            if (inside == null) continue;

            int block = inside.Value ? BlockRegistry.Air : PatternGenerator.BlockAt(voxel.X, voxel.Y, voxel.Z);
            Assert.True(block == world.GetBlock(voxel.X, voxel.Y, voxel.Z), $"{voxel}: expected block {block}, the world has {world.GetBlock(voxel.X, voxel.Y, voxel.Z)}");
        }
    }

    [Fact]
    public void RockOfOneKindCostsAPieceNoArrays()
    {
        static VoxelBody Photograph(bool mixedRock)
        {
            using VoxelWorld world = Patterned(mixedRock);
            return world.CopyInside(StraightDown(), "photo", Reach)!;
        }

        VoxelBody plain = Photograph(mixedRock: false);
        VoxelBody mixed = Photograph(mixedRock: true);

        // The same blocks are solid either way; only where the rock is one block throughout do
        // the slabs that lie inside the view whole, three by three of them, come without arrays
        Assert.Equal(mixed.CountSolid(), plain.CountSolid());
        Assert.True(plain.AllocatedParts + 9 <= mixed.AllocatedParts,
            $"{plain.AllocatedParts} sub-chunks hold an array for plain rock, {mixed.AllocatedParts} for mixed");
    }

    /// <summary>
    /// A photograph of a photograph: the piece stands turned in the world, and the second volume
    /// cuts it along rows of its own grid, sub-chunk by sub-chunk.
    /// </summary>
    [Fact]
    public void ATurnedPieceSplitsBetweenCopyAndCarveBlockForBlock()
    {
        using VoxelWorld world = Patterned();
        FrustumVolume first = AcrossTheMap();

        VoxelBody piece = world.CopyInside(first, "photo", Reach)!;
        (int originX, int originY, int originZ) = piece.ColorOrigin;

        piece.Orientation = Quaternion.CreateFromYawPitchRoll(0.7f, 0.3f, -0.4f);
        piece.Position += new Vector3(5f, 20f, -3f);

        Vector3 eye = piece.Position + new Vector3(-38f, 12f, -26f);
        FrustumVolume second = FrustumVolume.FromPose(CameraPose.FromLook(eye, piece.Position - eye, Vector3.UnitY, -0.3f), 0.8f, 0.8f, 0.3f, 100f);
        const float secondReach = 25f;

        VoxelBody copy = piece.CopyInside(second, secondReach)!;
        Assert.NotNull(copy);
        Assert.True(piece.CarveInside(second, secondReach) > 0);

        var random = new Random(7);
        int taken = 0, left = 0;

        for (int i = 0; i < 80_000; i++)
        {
            (int x, int y, int z) = (random.Next(piece.Size), random.Next(piece.Size), random.Next(piece.Size));

            // The piece's grid is the world's, moved: this voxel was the world's block at the piece's origin plus its place in the grid
            var source = (X: originX + x, Y: originY + y, Z: originZ + z);
            bool? inFirst = Inside(first, Centre(source), Reach);
            if (inFirst == null) continue;

            int block = inFirst.Value ? PatternGenerator.BlockAt(source.X, source.Y, source.Z) : BlockRegistry.Air;

            Vector3 centre = piece.ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
            bool? inSecond = Inside(second, centre, secondReach);
            if (inSecond == null) continue;

            Assert.True((inSecond.Value ? block : BlockRegistry.Air) == BlockIn(copy, centre), $"({x}, {y}, {z}) in the copy");
            Assert.True((inSecond.Value ? BlockRegistry.Air : block) == BlockIn(piece, centre), $"({x}, {y}, {z}) in what is left");

            if (block == BlockRegistry.Air) continue;
            if (inSecond.Value) taken++; else left++;
        }

        Assert.True(taken > 300 && left > 300, $"{taken} samples taken, {left} left");
    }

    /// <summary>
    /// A kilometre: the world is loaded along the whole length of the view, and the piece that
    /// comes out is a grid of more than thirty thousand sub-chunks, nearly all of them without an
    /// array of their own.
    /// </summary>
    [Fact]
    public void AKilometreDeepCopyAndCarveKeepEveryBlockInItsPlace()
    {
        const float depth = 1000f;
        const float reach = 100f;

        using var world = new VoxelWorld(null, new PatternGenerator(), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(new Vector3(500f, 48f, 115f), 19);

        CameraPose pose = CameraPose.FromLook(new Vector3(0.3f, 55.4f, 0.7f), new Vector3(1f, -0.03f, 0.12f), Vector3.UnitY, 0.1f);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 0.358f, 0.358f, 0.3f, depth);

        VoxelBody piece = world.CopyInside(volume, "photo", reach)!;
        Assert.NotNull(piece);
        Assert.InRange(piece.Size, 992, VoxelBody.MaxSize);
        Assert.True(piece.CountSolid() > 5_000_000, $"only {piece.CountSolid()} blocks in a kilometre of ground");
        Assert.True(piece.AllocatedParts * 10 < piece.ChunkCount, $"{piece.AllocatedParts} of {piece.ChunkCount} sub-chunks hold an array");

        Assert.True(world.CarveInside(volume, reach));

        int solidInside = 0, solidFar = 0;
        foreach ((int X, int Y, int Z) voxel in Voxels(volume, 80_000, seed: 8))
        {
            Vector3 centre = Centre(voxel);
            bool? inside = Inside(volume, centre, reach);
            if (inside == null) continue;

            int block = PatternGenerator.BlockAt(voxel.X, voxel.Y, voxel.Z);
            int inPiece = inside.Value ? block : BlockRegistry.Air;
            int inWorld = inside.Value ? BlockRegistry.Air : block;

            Assert.True(inPiece == BlockIn(piece, centre), $"{voxel}: expected block {inPiece} in the piece, it has {BlockIn(piece, centre)}");
            Assert.True(inWorld == world.GetBlock(voxel.X, voxel.Y, voxel.Z), $"{voxel}: expected block {inWorld} in the world, it has {world.GetBlock(voxel.X, voxel.Y, voxel.Z)}");

            if (!inside.Value || block == BlockRegistry.Air) continue;
            solidInside++;
            if (voxel.X > 700) solidFar++;
        }

        Assert.True(solidInside > 5000 && solidFar > 1000, $"{solidInside} solid samples inside, {solidFar} of them past 700 m");
    }

    [Fact]
    public void ACarveThatEmptiesASlabLetsGoOfItsArray()
    {
        using VoxelWorld world = Patterned();

        Assert.True(world.CarveInside(StraightDown(), Reach));

        for (int y = 1; y < Height; y++) Assert.Equal(BlockRegistry.Air, world.GetBlock(16, y, 16));

        // The chunk under the eye: its middle slab was dug out entirely, the lowest only in part
        Assert.True(world.TryGetChunk(new ChunkCoord(0, 0), out Chunk chunk));
        Assert.Null(chunk.SlabBlocks(1, out byte uniform));
        Assert.Equal(BlockRegistry.Air, uniform);
    }
}

/// <summary>
/// Photographing and putting down, over and over, into ground that is full of blocks and onto
/// the pieces of earlier photographs, the way the game does it but without a window. After every
/// round the place the photograph went to holds exactly what the photograph showed, nothing of
/// what stood there before, and nothing outside it has changed.
/// </summary>
public class PhotographStressTests
{
    private const int Height = 96;
    private const float Reach = 40f;

    /// <summary>A point this far from every face of a volume is inside or outside it whatever the cut along the faces does</summary>
    private const float Clear = 1f;

    /// <summary>Solid rock with a little air on top: wherever a photograph goes, it goes into blocks</summary>
    private sealed class DenseGenerator : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
            {
                int worldX = coord.X * Chunk.Size + x;
                int worldZ = coord.Z * Chunk.Size + z;
                int ground = 70 + (((worldX * 5 + worldZ * 3) % 7) + 7) % 7;

                for (int y = 0; y < ground; y++)
                    blocks[Chunk.Index(x, y, z)] = y < 64 ? BlockRegistry.Stone : ((worldX + y + worldZ) & 1) == 0 ? BlockRegistry.Terrain : BlockRegistry.Stone;
            }
        }
    }

    private static bool WorldSolid(VoxelWorld world, Vector3 point)
        => world.GetSubVoxel(
            (int)MathF.Floor(point.X * SubVoxels.Divisions),
            (int)MathF.Floor(point.Y * SubVoxels.Divisions),
            (int)MathF.Floor(point.Z * SubVoxels.Divisions)) != 0;

    private static bool AnySolid(List<VoxelBody> bodies, Vector3 point)
    {
        foreach (VoxelBody body in bodies)
            if (body.IsSolidAt(point)) return true;

        return false;
    }

    private static Vector3 Direction(Random random, float lowestPitch, float highestPitch)
    {
        float yaw = random.NextSingle() * MathF.Tau;
        float pitch = lowestPitch + random.NextSingle() * (highestPitch - lowestPitch);
        return new Vector3(MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Sin(yaw) * MathF.Cos(pitch));
    }

    private static List<Vector3> PointsIn(FrustumVolume volume, Random random, int count)
    {
        var points = new List<Vector3>(count);
        Vector3 min = volume.Bounds.Min;
        Vector3 size = volume.Bounds.Max - min;

        for (int i = 0; i < count; i++)
        {
            var point = min + new Vector3(random.NextSingle() * size.X, random.NextSingle() * size.Y, random.NextSingle() * size.Z);
            if (point.Y is > 1f and < Height - 1f) points.Add(point);
        }

        return points;
    }

    [Fact]
    public void RoundAfterRoundThePlaceHoldsExactlyWhatThePhotographShowed()
    {
        using var world = new VoxelWorld(null, new DenseGenerator(), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(new Vector3(16f, 60f, 16f), 12);

        var random = new Random(2026);
        var bodies = new List<VoxelBody>();
        int photographed = 0, carvedFromPieces = 0, photographsOfPieces = 0;

        for (int round = 0; round < 12; round++)
        {
            float tan = 0.3f + random.NextSingle() * 0.2f;
            float depth = 90f + random.NextSingle() * 110f;

            // Shot from above the ground, down into it; every other round at a piece that already lies there
            var eye = new Vector3(random.NextSingle() * 80f - 40f, 74f + random.NextSingle() * 14f, random.NextSingle() * 80f - 40f);
            Vector3 look = bodies.Count > 0 && round % 2 == 1
                ? bodies[random.Next(bodies.Count)].Position - eye
                : Direction(random, -0.9f, -0.15f);
            CameraPose shotPose = CameraPose.FromLook(eye, look, Vector3.UnitY, random.NextSingle() - 0.5f);
            FrustumVolume shot = FrustumVolume.FromPose(shotPose, tan, tan, 0.3f, depth);

            // What is there before the photograph, well inside its frame
            List<Vector3> shown = PointsIn(shot, random, 3000).FindAll(point => shot.SignedDistance(point) > Clear);
            List<bool> shownSolid = shown.ConvertAll(point => WorldSolid(world, point) || AnySolid(bodies, point));

            var pieces = new List<VoxelBody>();
            if (world.CopyInside(shot, "photo", Reach) is { } terrain) pieces.Add(terrain);
            foreach (VoxelBody body in bodies)
            {
                if (body.CopyInside(shot, Reach) is not { } copy) continue;
                pieces.Add(copy);
                photographsOfPieces++;
            }

            // Put down somewhere else, again into the ground or onto an earlier piece
            var standing = new Vector3(random.NextSingle() * 80f - 40f, 74f + random.NextSingle() * 14f, random.NextSingle() * 80f - 40f);
            Vector3 facing = bodies.Count > 0 && round % 3 == 2
                ? bodies[random.Next(bodies.Count)].Position - standing
                : Direction(random, -0.9f, -0.2f);
            CameraPose placePose = CameraPose.FromLook(standing, facing, Vector3.UnitY, random.NextSingle() * 2f - 1f);
            FrustumVolume place = FrustumVolume.FromPose(placePose, tan, tan, 0.3f, depth);

            List<Vector3> around = PointsIn(place, random, 3000);
            List<bool> worldBefore = around.ConvertAll(point => WorldSolid(world, point));
            List<bool> bodiesBefore = around.ConvertAll(point => AnySolid(bodies, point));

            world.CarveInside(place, Reach);
            foreach (VoxelBody body in bodies.ToArray())
            {
                int changed = body.CarveInside(place, Reach);
                carvedFromPieces += changed;
                if (changed > 0 && body.CountSolid() == 0) bodies.Remove(body);
            }

            // Where the photograph goes nothing of before is left, and beside it nothing has changed
            for (int i = 0; i < around.Count; i++)
            {
                float distance = place.SignedDistance(around[i]);

                if (distance > Clear)
                {
                    Assert.False(WorldSolid(world, around[i]), $"round {round}: the world is still solid at {around[i]}, inside the place");
                    Assert.False(AnySolid(bodies, around[i]), $"round {round}: an earlier piece is still solid at {around[i]}, inside the place");
                }
                else if (distance < -Clear)
                {
                    Assert.True(worldBefore[i] == WorldSolid(world, around[i]), $"round {round}: the world changed at {around[i]}, outside the place");
                    Assert.True(bodiesBefore[i] == AnySolid(bodies, around[i]), $"round {round}: the pieces changed at {around[i]}, outside the place");
                }
            }

            (Quaternion rotation, Vector3 translation) = CameraPose.Between(shotPose, placePose);
            foreach (VoxelBody piece in pieces)
            {
                piece.Position = Vector3.Transform(piece.Position, rotation) + translation;
                piece.Orientation = Quaternion.Normalize(rotation * piece.Orientation);
            }

            // The pieces, moved, show what the photograph showed
            for (int i = 0; i < shown.Count; i++)
            {
                Vector3 moved = Vector3.Transform(shown[i], rotation) + translation;
                Assert.True(shownSolid[i] == AnySolid(pieces, moved), $"round {round}: {shown[i]} was {(shownSolid[i] ? "solid" : "air")} in the photograph and is not where it was put down");
                if (shownSolid[i]) photographed++;
            }

            bodies.AddRange(pieces);
        }

        // The rounds really were what the test is for: full of blocks, onto and of earlier pieces
        Assert.True(photographed > 2000, $"only {photographed} solid samples were photographed");
        Assert.True(carvedFromPieces > 100_000, $"only {carvedFromPieces} voxels were carved out of earlier pieces");
        Assert.True(photographsOfPieces >= 10, $"only {photographsOfPieces} photographs held an earlier piece");

        // And it stays in bounds: arrays only where blocks and air mix
        foreach (VoxelBody body in bodies)
            Assert.True(body.AllocatedParts <= body.ChunkCount && body.DirtyChunkCount <= body.ChunkCount);
    }
}

public class SparseBodyTests
{
    private const byte Rock = BlockRegistry.Stone;

    [Fact]
    public void BlocksComeBackAcrossSubChunkBorders()
    {
        var body = new VoxelBody("grid", size: 96, voxelScale: 1f);
        (int X, int Y, int Z)[] places = { (0, 0, 0), (31, 31, 31), (32, 31, 31), (31, 32, 64), (95, 95, 95), (40, 70, 5) };

        foreach ((int x, int y, int z) in places) body.Set(x, y, z, Rock);

        foreach ((int x, int y, int z) in places) Assert.Equal(Rock, body.Get(x, y, z));
        Assert.Equal(BlockRegistry.Air, body.Get(33, 31, 31));
        Assert.Equal(BlockRegistry.Air, body.Get(-1, 0, 0));
        Assert.Equal(BlockRegistry.Air, body.Get(96, 0, 0));
        Assert.Equal(places.Length, body.CountSolid());
    }

    [Fact]
    public void AnEmptyBodyHoldsNoArrays()
    {
        var body = new VoxelBody("empty", size: 160, voxelScale: 1f);
        Assert.Equal(0, body.AllocatedParts);
        Assert.True(body.IsEmpty);

        body.Set(150, 150, 150, Rock);
        Assert.Equal(1, body.AllocatedParts);
        Assert.False(body.IsEmpty);

        // Taken out again: the sub-chunk still has its array, but nothing solid is in it
        body.Set(150, 150, 150, BlockRegistry.Air);
        Assert.True(body.IsEmpty);
    }

    [Fact]
    public void ABodyCarvedAwayEntirelyIsEmpty()
    {
        var body = new VoxelBody("gone", size: 64, voxelScale: 1f) { Position = new Vector3(32f) };
        for (int z = 20; z < 44; z++)
        for (int y = 20; y < 44; y++)
        for (int x = 20; x < 44; x++)
            body.Set(x, y, z, Rock);

        Assert.False(body.IsEmpty);

        CameraPose pose = CameraPose.FromLook(new Vector3(32f, 32f, -40f), Vector3.UnitZ, Vector3.UnitY);
        body.CarveInside(FrustumVolume.FromPose(pose, 1f, 1f, 0.3f, 200f));

        Assert.True(body.IsEmpty);
        Assert.Equal(0, body.CountSolid());
        Assert.Equal(0, body.AllocatedParts);
    }

    [Fact]
    public void ARowReadsAcrossSubChunksAndPastTheGrid()
    {
        var body = new VoxelBody("row", size: 64, voxelScale: 1f);
        body.Set(0, 5, 7, Rock);
        body.Set(31, 5, 7, Rock);
        body.Set(32, 5, 7, Rock);
        body.Set(63, 5, 7, Rock);

        var row = new byte[68];
        Array.Fill(row, (byte)99);
        body.CopyRow(-2, 5, 7, row);

        for (int i = 0; i < row.Length; i++)
        {
            int x = i - 2;
            Assert.Equal(x is 0 or 31 or 32 or 63 ? Rock : BlockRegistry.Air, row[i]);
        }

        Array.Fill(row, (byte)99);
        body.CopyRow(-2, 64, 7, row);
        Assert.All(row, block => Assert.Equal(BlockRegistry.Air, block));
    }

    [Fact]
    public void TheCoreOfAFilledBodyNeedsNoArrayAndNoMesh()
    {
        // The radius reaches far past the grid, so every voxel comes out as core
        var body = new VoxelBody("solid", size: 96, voxelScale: 1f);
        body.FillSphere(radiusVoxels: 200f, crust: BlockRegistry.Terrain, core: Rock, seed: 3);

        Assert.Equal(0, body.AllocatedParts);
        Assert.Equal(96 * 96 * 96, body.CountSolid());

        Assert.True(body.IsSurfaceFree(48, 48, 48), "solid all around, yet taken for a surface");
        Assert.False(body.IsSurfaceFree(0, 0, 0), "solid up to the edge of the grid is a surface");
    }

    [Fact]
    public void ABodyCannotOutgrowItsIndex()
    {
        // Shaped voxels are kept by their index in the whole grid, which has to fit an int
        Assert.True((long)VoxelBody.MaxSize * VoxelBody.MaxSize * VoxelBody.MaxSize <= int.MaxValue);

        int next = VoxelBody.MaxSize + VoxelBody.ChunkSize;
        Assert.True((long)next * next * next > int.MaxValue);
        Assert.Throws<ArgumentException>(() => new VoxelBody("too big", next, 1f));
    }

    [Fact]
    public void DirtySubChunksAreCounted()
    {
        var body = new VoxelBody("count", size: 96, voxelScale: 1f);
        Assert.Equal(body.ChunkCount, body.DirtyChunkCount);

        for (int i = 0; i < body.ChunkCount; i++) body.MarkChunkClean(i);
        body.MarkChunkClean(0); // cleaning twice must not count twice
        Assert.Equal(0, body.DirtyChunkCount);

        body.Set(40, 40, 40, Rock); // in the middle of a sub-chunk
        Assert.Equal(1, body.DirtyChunkCount);

        body.Set(32, 40, 40, Rock); // on its border: the neighbour's faces change too
        Assert.Equal(2, body.DirtyChunkCount);

        body.MarkAllDirty();
        Assert.Equal(body.ChunkCount, body.DirtyChunkCount);
    }

    [Fact]
    public void ACutThroughOneEndLeavesTheRestOfALongBodyClean()
    {
        var body = new VoxelBody("long", size: 320, voxelScale: 1f) { Position = new Vector3(160f) };
        for (int z = 150; z < 170; z++)
        for (int y = 150; y < 170; y++)
        for (int x = 0; x < 320; x++)
            body.Set(x, y, z, Rock);
        for (int i = 0; i < body.ChunkCount; i++) body.MarkChunkClean(i);

        // A narrow look across the bar near one end
        CameraPose pose = CameraPose.FromLook(new Vector3(20f, 160f, 120f), Vector3.UnitZ, Vector3.UnitY);
        Assert.True(body.CarveInside(FrustumVolume.FromPose(pose, 0.2f, 0.2f, 0.3f, 80f)) > 0);

        Assert.InRange(body.DirtyChunkCount, 1, 40);
        Assert.Equal(BlockRegistry.Air, body.Get(20, 160, 160));
        Assert.Equal(Rock, body.Get(300, 160, 160));
    }

    [Fact]
    public void ABodySaysSoBeforeItChanges()
    {
        var body = new VoxelBody("told", size: 64, voxelScale: 1f) { Position = new Vector3(32f) };
        int told = 0;
        body.Changing = () => told++;

        body.Set(10, 10, 10, Rock);
        Assert.Equal(1, told);

        body.Set(10, 10, 10, Rock); // the same block again changes nothing
        Assert.Equal(1, told);

        byte[] half = SubVoxels.NewFull();
        SubVoxels.Set(half, 0, 0, 0, 0f);
        body.SetRefinement(10, 10, 10, half);
        Assert.Equal(2, told);

        // A volume that misses the body leaves it alone, one that reaches it does not
        CameraPose away = CameraPose.FromLook(new Vector3(500f, 500f, 500f), Vector3.UnitX, Vector3.UnitY);
        body.CarveInside(FrustumVolume.FromPose(away, 0.3f, 0.3f, 0.3f, 20f));
        Assert.Equal(2, told);

        CameraPose at = CameraPose.FromLook(new Vector3(10.5f, 10.5f, 0.5f), Vector3.UnitZ, Vector3.UnitY);
        Assert.True(body.CarveInside(FrustumVolume.FromPose(at, 0.3f, 0.3f, 0.3f, 30f)) > 0);
        Assert.Equal(3, told);
    }

    [Fact]
    public void ShapesAreFoundNearTheirSubChunkOnly()
    {
        var body = new VoxelBody("shapes", size: 160, voxelScale: 1f);
        body.Set(40, 40, 40, Rock);
        Assert.False(body.HasShapesNear(40, 40, 40));

        byte[] half = SubVoxels.NewFull();
        SubVoxels.Set(half, 0, 0, 0, 0f);
        body.SetRefinement(40, 40, 40, half);

        Assert.True(body.HasShapesNear(40, 40, 40));
        Assert.True(body.HasShapesNear(70, 10, 70), "the sub-chunk next to the one with the shape");
        Assert.False(body.HasShapesNear(120, 120, 120));

        body.Set(40, 40, 40, BlockRegistry.Air);
        Assert.False(body.HasShapesNear(40, 40, 40));
    }

    [Fact]
    public void ASubChunkNextToSomethingIsNotSurfaceFree()
    {
        var body = new VoxelBody("air", size: 160, voxelScale: 1f);
        Assert.True(body.IsSurfaceFree(80, 80, 80));

        body.Set(40, 40, 40, Rock);

        Assert.False(body.IsSurfaceFree(40, 40, 40));
        Assert.False(body.IsSurfaceFree(0, 0, 0), "a neighbour of the sub-chunk with the block in it");
        Assert.True(body.IsSurfaceFree(130, 130, 130), "far from the only block");
    }
}

public class ChunkRunTests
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

    private static Chunk Flat() => new(new ChunkCoord(0, 0), 64, new FlatGenerator());

    [Fact]
    public void ClearingARunTakesThoseBlocksAndNoOthers()
    {
        Chunk chunk = Flat();
        Assert.Equal(1, chunk.AllocatedSlabs); // the lower slab is all terrain, the upper one mixed

        Assert.True(chunk.ClearRun(3, 10, 5, 8));

        for (int x = 0; x < Chunk.Size; x++)
            Assert.Equal(x is >= 3 and < 11 ? BlockRegistry.Air : BlockRegistry.Terrain, chunk.GetLocal(x, 10, 5, 64));
        Assert.Equal(BlockRegistry.Terrain, chunk.GetLocal(3, 11, 5, 64));
        Assert.Equal(BlockRegistry.Terrain, chunk.GetLocal(3, 10, 6, 64));

        Assert.True(chunk.Modified);
        Assert.Equal(2, chunk.AllocatedSlabs);
    }

    [Fact]
    public void ClearingAirChangesNothing()
    {
        Chunk chunk = Flat();

        Assert.False(chunk.ClearRun(0, 50, 0, Chunk.Size));
        Assert.False(chunk.Modified);
        Assert.Equal(1, chunk.AllocatedSlabs);
    }

    [Fact]
    public void ClearingARunDropsTheShapesInIt()
    {
        Chunk chunk = Flat();

        byte[] half = SubVoxels.NewFull();
        SubVoxels.Set(half, 0, 0, 0, 0f);
        chunk.SetRefinement(4, 10, 5, half, 64);
        chunk.SetRefinement(20, 10, 5, half, 64);

        chunk.ClearRun(3, 10, 5, 8);

        Assert.False(chunk.TryGetRefinement(4, 10, 5, 64, out _));
        Assert.True(chunk.TryGetRefinement(20, 10, 5, 64, out _));
    }

    [Fact]
    public void ASlabClearedRowByRowCompactsToNothing()
    {
        Chunk chunk = Flat();

        for (int y = 0; y < Chunk.SlabHeight; y++)
        for (int z = 0; z < Chunk.Size; z++)
            chunk.ClearRun(0, y, z, Chunk.Size);

        Assert.Equal(2, chunk.AllocatedSlabs);
        chunk.CompactSlab(0);

        Assert.Equal(1, chunk.AllocatedSlabs);
        Assert.Equal(BlockRegistry.Air, chunk.GetLocal(5, 5, 5, 64));
    }
}
