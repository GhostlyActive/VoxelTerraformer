using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.Rendering;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// Taking a carve back. Before a volume is cut out of the world or out of a body, what it
/// reaches into can be held on to, and put back later: not roughly, but block for block and
/// shape for shape, whatever was done to the place in between.
/// </summary>
public class KeepRestoreTests
{
    private const int Height = 96;
    private const float Reach = 30f;

    /// <summary>Rock of one kind below, rolling ground of two materials on it, and single blocks scattered through the air</summary>
    private sealed class PatternGenerator : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < worldHeight; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockAt(coord.X * Chunk.Size + x, y, coord.Z * Chunk.Size + z);
        }

        private static byte BlockAt(int x, int y, int z)
        {
            if (y < 32) return BlockRegistry.Stone;

            int ground = 40 + Mod(x * 7 + z * 13, 9);
            if (y < ground) return Mod(x + y + z, 3) == 0 ? BlockRegistry.Stone : BlockRegistry.Terrain;

            return y is >= 52 and < 60 && Mod(x * 3 + y * 5 + z * 7, 11) == 0 ? BlockRegistry.Stone : BlockRegistry.Air;
        }

        private static int Mod(int value, int divisor) => (value % divisor + divisor) % divisor;
    }

    private static readonly Vector3 Home = new(16f, 48f, 16f);

    private static VoxelWorld Patterned()
    {
        var world = new VoxelWorld(null, new PatternGenerator(), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(Home, 4);
        return world;
    }

    /// <summary>From above the ground, across it and down into the rock: through the scattered blocks, the mixed ground and the slab of one block</summary>
    private static FrustumVolume IntoTheGround(float side = 0f)
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(-20f + side, 58f, -14f), new Vector3(1f, -0.55f, 0.7f), Vector3.UnitY);
        return FrustumVolume.FromPose(pose, 0.35f, 0.35f, 0.3f, 70f);
    }

    /// <summary>A world that already has cut blocks in it: an earlier carve left shapes along its faces</summary>
    private static VoxelWorld CutBefore()
    {
        VoxelWorld world = Patterned();
        Assert.True(world.CarveInside(IntoTheGround(side: 6f), Reach));
        Assert.Contains(world.Chunks, chunk => chunk.RefinementCount > 0);
        return world;
    }

    [Fact]
    public void WhatACarveTookOutOfTheWorldComesBackBlockForBlock()
    {
        using VoxelWorld world = CutBefore();
        WorldSnapshot before = WorldSnapshot.Of(world);

        VoxelWorld.KeptSlabs kept = world.Keep(IntoTheGround());
        Assert.True(world.CarveInside(IntoTheGround(), Reach));

        // The carve went through mixed ground, through blocks the earlier one had cut, and into the rock that is one block throughout
        Assert.True(before.Differing(world) > 4);
        Assert.True(kept.MemoryBytes > 0);

        world.Restore(kept);

        Assert.Equal(0, before.Differing(world));
    }

    /// <summary>What was kept is not used up by putting it back: the same place can be carved and restored again</summary>
    [Fact]
    public void WhatWasKeptCanBePutBackAgain()
    {
        using VoxelWorld world = CutBefore();
        WorldSnapshot before = WorldSnapshot.Of(world);

        VoxelWorld.KeptSlabs kept = world.Keep(IntoTheGround());

        for (int round = 0; round < 2; round++)
        {
            Assert.True(world.CarveInside(IntoTheGround(), Reach));
            world.Restore(kept);
            Assert.Equal(0, before.Differing(world));
        }
    }

    /// <summary>
    /// The player walks off after the carve and the chunks are unloaded. They are kept, because
    /// they were changed, and are put right where they wait: back at the place, nothing shows
    /// that it was ever cut.
    /// </summary>
    [Fact]
    public void ItComesBackWhereTheWorldWasUnloadedMeanwhile()
    {
        using VoxelWorld world = CutBefore();
        WorldSnapshot before = WorldSnapshot.Of(world);

        VoxelWorld.KeptSlabs kept = world.Keep(IntoTheGround());
        Assert.True(world.CarveInside(IntoTheGround(), Reach));

        var farAway = new Vector3(5000f, 48f, 5000f);
        for (int frame = 0; frame < 200 && before.Chunks.Any(coord => world.TryGetChunk(coord, out _)); frame++)
            world.UpdateStreaming(farAway);

        Assert.DoesNotContain(before.Chunks, coord => world.TryGetChunk(coord, out _));

        world.Restore(kept);
        world.EnsureAround(Home, 4);

        Assert.Equal(0, before.Differing(world));
    }

    [Fact]
    public void PuttingItBackHasItsColumnsMeshedAgain()
    {
        using VoxelWorld world = Patterned();

        VoxelWorld.KeptSlabs kept = world.Keep(IntoTheGround());

        var carved = new HashSet<ChunkCoord>();
        world.ChunkDirty += Carved;
        Assert.True(world.CarveInside(IntoTheGround(), Reach));
        world.ChunkDirty -= Carved;

        var restored = new HashSet<ChunkCoord>();
        world.ChunkDirty += (coord, _, _, reason) =>
        {
            Assert.Equal(MeshReason.Edit, reason);
            restored.Add(coord);
        };
        world.Restore(kept);

        Assert.NotEmpty(carved);
        Assert.Subset(restored, carved);

        void Carved(ChunkCoord coord, int low, int high, MeshReason reason) => carved.Add(coord);
    }

    // --- Bodies ---

    /// <summary>A piece of the patterned ground, cut out at an angle so its faces are shaped, and stood somewhere else at a slant</summary>
    private static VoxelBody Piece()
    {
        using VoxelWorld world = Patterned();

        VoxelBody piece = world.CopyInside(IntoTheGround(), "piece", Reach)!;
        Assert.True(piece.RefinementCount > 0);

        piece.Position = new Vector3(300f, 80f, -40f);
        piece.Orientation = Quaternion.CreateFromYawPitchRoll(0.7f, 0.2f, -0.4f);
        return piece;
    }

    /// <summary>A frame that goes through the piece from the side</summary>
    private static FrustumVolume Through(VoxelBody piece, float tanHalf = 0.12f)
    {
        Vector3 from = piece.Position + new Vector3(-60f, 9f, 14f);
        return FrustumVolume.FromPose(CameraPose.FromLook(from, piece.Position - from, Vector3.UnitY), tanHalf, tanHalf, 0.3f, 140f);
    }

    [Fact]
    public void WhatACarveTookOutOfABodyComesBackVoxelForVoxel()
    {
        VoxelBody piece = Piece();
        BodySnapshot before = BodySnapshot.Of(piece);
        FrustumVolume volume = Through(piece);

        VoxelBody.KeptParts kept = piece.Keep(volume)!;
        int solid = piece.CountSolid();
        Assert.True(piece.CarveInside(volume, Reach) > 100);
        Assert.True(piece.CountSolid() < solid);

        for (int chunk = 0; chunk < piece.ChunkCount; chunk++) piece.MarkChunkClean(chunk);

        piece.Restore(kept);

        before.AssertSame(piece);
        Assert.Equal(solid, piece.CountSolid());
        Assert.True(piece.DirtyChunkCount > 0, "what came back is not meshed again");
        Assert.True(kept.MemoryBytes > 0);
    }

    /// <summary>The voxels are the body's own: put back, they are where the body is now, not where it was cut</summary>
    [Fact]
    public void ABodyIsWholeAgainWhereverItHasMovedTo()
    {
        VoxelBody piece = Piece();
        BodySnapshot before = BodySnapshot.Of(piece);
        FrustumVolume volume = Through(piece);

        VoxelBody.KeptParts kept = piece.Keep(volume)!;
        Assert.True(piece.CarveInside(volume, Reach) > 100);

        var moved = new Vector3(-12f, 500f, 77f);
        Quaternion turned = Quaternion.CreateFromYawPitchRoll(2.1f, -0.6f, 1.3f);
        piece.Position = moved;
        piece.Orientation = turned;

        piece.Restore(kept);

        before.AssertSame(piece);
        Assert.Equal(moved, piece.Position);
        Assert.Equal(turned, piece.Orientation);
    }

    [Fact]
    public void ABodyCarvedAwayEntirelyComesBack()
    {
        VoxelBody piece = Piece();
        BodySnapshot before = BodySnapshot.Of(piece);
        FrustumVolume all = Through(piece, tanHalf: 2f);

        VoxelBody.KeptParts kept = piece.Keep(all)!;
        piece.CarveInside(all, Reach);
        Assert.True(piece.IsEmpty);
        Assert.Equal(0, piece.AllocatedParts);

        piece.Restore(kept);

        before.AssertSame(piece);
    }

    [Fact]
    public void AVolumeThatMissesABodyKeepsNothingOfIt()
    {
        VoxelBody piece = Piece();

        var elsewhere = FrustumVolume.FromPose(CameraPose.FromLook(piece.Position + new Vector3(0f, 900f, 0f), Vector3.UnitY, Vector3.UnitX), 0.3f, 0.3f, 0.3f, 50f);

        Assert.Null(piece.Keep(elsewhere));
    }
}

/// <summary>Every block and every shape of the loaded world at one moment, to tell later whether anything at all is different</summary>
internal sealed class WorldSnapshot
{
    private sealed record ChunkState(byte[] Blocks, Dictionary<int, byte[]> Shapes);

    private readonly Dictionary<ChunkCoord, ChunkState> _chunks;

    private WorldSnapshot(Dictionary<ChunkCoord, ChunkState> chunks) => _chunks = chunks;

    public IEnumerable<ChunkCoord> Chunks => _chunks.Keys;

    public static WorldSnapshot Of(VoxelWorld world)
        => new(world.Chunks.ToDictionary(
            chunk => chunk.Coord,
            chunk => new ChunkState(chunk.ToFlatArray(), chunk.Refinements.ToDictionary(shape => shape.Key, shape => (byte[])shape.Value.Clone()))));

    /// <summary>Do both hold the same chunks, with the same blocks and shapes?</summary>
    public bool SameAs(WorldSnapshot other)
    {
        if (_chunks.Count != other._chunks.Count) return false;

        foreach ((ChunkCoord coord, ChunkState state) in _chunks)
        {
            if (!other._chunks.TryGetValue(coord, out ChunkState? theirs)) return false;
            if (!state.Blocks.AsSpan().SequenceEqual(theirs.Blocks) || state.Shapes.Count != theirs.Shapes.Count) return false;

            foreach ((int index, byte[] field) in state.Shapes)
                if (!theirs.Shapes.TryGetValue(index, out byte[]? shape) || !field.AsSpan().SequenceEqual(shape))
                    return false;
        }

        return true;
    }

    /// <summary>How many of the chunks differ now, in a block or in a shape; every one of them has to be loaded</summary>
    public int Differing(VoxelWorld world)
    {
        int differing = 0;

        foreach ((ChunkCoord coord, ChunkState state) in _chunks)
        {
            Assert.True(world.TryGetChunk(coord, out Chunk chunk), $"chunk {coord} is not loaded");

            bool same = state.Blocks.AsSpan().SequenceEqual(chunk.ToFlatArray()) && state.Shapes.Count == chunk.Refinements.Count;
            foreach ((int index, byte[] field) in state.Shapes)
                same = same && chunk.Refinements.TryGetValue(index, out byte[]? now) && field.AsSpan().SequenceEqual(now);

            if (!same) differing++;
        }

        return differing;
    }
}

/// <summary>Every voxel and every shape of a body at one moment, and where it stood</summary>
internal sealed class BodySnapshot
{
    private readonly byte[] _blocks;
    private readonly Dictionary<(int X, int Y, int Z), byte[]> _shapes = new();
    private readonly int _parts;

    public Vector3 Position { get; }
    public Quaternion Orientation { get; }

    private BodySnapshot(VoxelBody body)
    {
        _blocks = new byte[body.Size * body.Size * body.Size];
        _parts = body.AllocatedParts;
        Position = body.Position;
        Orientation = body.Orientation;

        for (int y = 0; y < body.Size; y++)
        for (int z = 0; z < body.Size; z++)
        for (int x = 0; x < body.Size; x++)
        {
            _blocks[x + body.Size * (z + body.Size * y)] = (byte)body.Get(x, y, z);
            if (body.TryGetRefinement(x, y, z, out byte[] field)) _shapes[(x, y, z)] = (byte[])field.Clone();
        }
    }

    public static BodySnapshot Of(VoxelBody body) => new(body);

    /// <summary>Fails unless the body holds, voxel for voxel and shape for shape, what it held then</summary>
    public void AssertSame(VoxelBody body)
    {
        var now = new BodySnapshot(body);

        Assert.True(_blocks.AsSpan().SequenceEqual(now._blocks), $"a voxel of {body.Name} differs");
        Assert.Equal(_shapes.Count, now._shapes.Count);
        Assert.Equal(_shapes.Count, body.RefinementCount);
        foreach (((int, int, int) at, byte[] field) in _shapes)
            Assert.True(now._shapes.TryGetValue(at, out byte[]? shape) && field.AsSpan().SequenceEqual(shape), $"the shape at {at} differs");

        Assert.Equal(_parts, now._parts);
    }
}
