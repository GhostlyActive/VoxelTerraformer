using System.Numerics;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// How far below a point the world is, or a body that lies still: what a falling body asks
/// once for a stretch of its way down. The answer has to be the one that asking "solid here?"
/// at every step of that way would give, down to the cells of a cut block: where a body comes
/// to lie must not depend on how it asks.
/// </summary>
public class SolidBelowTests
{
    private const int Height = 96;
    private const int Ground = 40;

    /// <summary>
    /// Flat ground, on it a tower, a deck on two walls with room under it, and a pillar whose
    /// top is the last row of a slab, with a slab of nothing but air over it
    /// </summary>
    private sealed class Yard : ITerrainGenerator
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
            if (y < Ground) return BlockRegistry.Stone;
            if (x is >= 28 and < 36 && z is >= 10 and < 18 && y < Ground + 30) return BlockRegistry.Stone;

            bool underTheDeck = x is >= 40 and < 60 && z is >= 30 and < 38;
            if (underTheDeck && y == Ground + 6) return BlockRegistry.Stone;
            if (underTheDeck && x is 40 or 59 && y < Ground + 6) return BlockRegistry.Stone;
            if (x is >= 70 and < 74 && z is >= 50 and < 54 && y < 2 * Chunk.SlabHeight) return BlockRegistry.Stone;

            return BlockRegistry.Air;
        }
    }

    private static VoxelWorld Build()
    {
        var world = new VoxelWorld(null, new Yard(), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(new Vector3(40f, Ground, 30f), 4);
        return world;
    }

    private static byte[] Field(Func<int, int, int, bool> solid)
    {
        byte[] field = SubVoxels.NewEmpty();

        for (int sz = 0; sz < SubVoxels.Divisions; sz++)
        for (int sy = 0; sy < SubVoxels.Divisions; sy++)
        for (int sx = 0; sx < SubVoxels.Divisions; sx++)
            if (solid(sx, sy, sz)) SubVoxels.Set(field, sx, sy, sz, 255f);

        return field;
    }

    private static void Shape(VoxelWorld world, int x, int y, int z, Func<int, int, int, bool> solid)
    {
        Assert.True(world.TryGetChunk(new ChunkCoord(x >> 5, z >> 5), out Chunk chunk));
        chunk.SetRefinement(x & 31, y, z & 31, Field(solid), Height);
    }

    /// <summary>
    /// An answer is right if no step of the way down before it is solid, a sixty-fourth of a
    /// metre at a time, and the way is solid where the answer says it begins to be; and with
    /// no answer, if no step within reach is solid
    /// </summary>
    private static void AssertRight(Func<Vector3, bool> solid, Vector3 point, float within, float asked, string where)
    {
        const float step = 1f / 64f;
        const float hair = 1e-3f;

        float upTo = float.IsPositiveInfinity(asked) ? within : asked - hair;

        for (int i = 0; i * step <= upTo; i++)
            Assert.False(solid(point - Vector3.UnitY * (i * step)), $"{where}: the answer is {asked} m, but {i * step} m down it is solid already");

        if (float.IsPositiveInfinity(asked)) return;

        Assert.True(asked <= within + hair, $"{where}: {asked} m is further than the {within} m asked for");
        Assert.True(solid(point - Vector3.UnitY * (asked == 0f ? 0f : asked + hair)), $"{where}: the answer is {asked} m, but nothing is solid there");
    }

    [Fact]
    public void TheWorldSaysHowFarBelowAPointItIs()
    {
        VoxelWorld world = Build();
        var feeler = new WorldFeeler(world);

        // Over open ground, over the tower, and in each of them
        Assert.Equal(10.5f, feeler.SolidBelow(new Vector3(5.5f, Ground + 10.5f, 5.5f), 100f), 4);
        Assert.Equal(2.25f, feeler.SolidBelow(new Vector3(30.5f, Ground + 32.25f, 12.5f), 100f), 4);
        Assert.Equal(0f, feeler.SolidBelow(new Vector3(30.5f, Ground + 12.5f, 12.5f), 100f));
        Assert.Equal(0f, feeler.SolidBelow(new Vector3(5.5f, Ground - 0.01f, 5.5f), 100f));

        // Only as far as asked: the ground is 10.5 m down
        Assert.Equal(float.PositiveInfinity, feeler.SolidBelow(new Vector3(5.5f, Ground + 10.5f, 5.5f), 10.4f));
        Assert.Equal(10.5f, feeler.SolidBelow(new Vector3(5.5f, Ground + 10.5f, 5.5f), 10.5f), 4);

        // From over the deck it is the deck, from under it the ground
        Assert.Equal(3f, feeler.SolidBelow(new Vector3(50.5f, Ground + 10f, 33.5f), 100f), 4);
        Assert.Equal(5.5f, feeler.SolidBelow(new Vector3(50.5f, Ground + 5.5f, 33.5f), 100f), 4);

        // The pillar's top is found under the slab of air over it
        Assert.Equal(16f, feeler.SolidBelow(new Vector3(71.5f, 80f, 51.5f), 100f), 4);

        // From above the world the way down begins in the air over it; below it nothing is
        Assert.Equal(Height + 20f - (Ground + 30), feeler.SolidBelow(new Vector3(30.5f, Height + 20f, 12.5f), 500f), 3);
        Assert.Equal(float.PositiveInfinity, feeler.SolidBelow(new Vector3(30.5f, -0.5f, 12.5f), 500f));

        // Where nothing is loaded, nothing is solid
        Assert.Equal(float.PositiveInfinity, feeler.SolidBelow(new Vector3(5000.5f, Ground + 10.5f, 12.5f), 500f));
    }

    [Fact]
    public void ACutBlockIsMetWhereItsCellsAre()
    {
        VoxelWorld world = Build();

        // The top block of the tower keeps its lower half; the one beside it only its western half
        Shape(world, 30, Ground + 29, 12, (_, y, _) => y < 4);
        Shape(world, 31, Ground + 29, 12, (x, _, _) => x < 4);

        // And a third keeps its upper half
        Shape(world, 33, Ground + 29, 12, (_, y, _) => y >= 4);

        var feeler = new WorldFeeler(world);

        // From in the half that is gone under it, the way down goes on to the block below; from over it, its top is met
        Assert.Equal(0.25f, feeler.SolidBelow(new Vector3(33.5f, Ground + 29.25f, 12.5f), 100f), 4);
        Assert.Equal(0f, feeler.SolidBelow(new Vector3(33.5f, Ground + 29.75f, 12.5f), 100f));
        Assert.Equal(1f, feeler.SolidBelow(new Vector3(33.5f, Ground + 31f, 12.5f), 100f), 4);

        // Onto the half that is left, from above and from inside the half that is gone
        Assert.Equal(1.5f, feeler.SolidBelow(new Vector3(30.5f, Ground + 31f, 12.5f), 100f), 4);
        Assert.Equal(0.25f, feeler.SolidBelow(new Vector3(30.5f, Ground + 29.75f, 12.5f), 100f), 4);
        Assert.Equal(0f, feeler.SolidBelow(new Vector3(30.5f, Ground + 29.25f, 12.5f), 100f));

        // Over the half that stands it is the block's top, over the one that is gone the block below
        Assert.Equal(1f, feeler.SolidBelow(new Vector3(31.25f, Ground + 31f, 12.5f), 100f), 4);
        Assert.Equal(2f, feeler.SolidBelow(new Vector3(31.75f, Ground + 31f, 12.5f), 100f), 4);
    }

    [Fact]
    public void TheWorldAnswersWhatAskingAtEveryStepOfTheWayDownWould()
    {
        VoxelWorld world = Build();
        var random = new Random(7);

        // Cut blocks all over the tower's top, the deck, the pillar and the ground around them
        for (int i = 0; i < 600; i++)
        {
            int x = random.Next(26, 76);
            int z = random.Next(8, 56);
            // The top block of the column, or the ground, which under the deck and in the tower is another
            int y = Height - 1;
            while (!BlockRegistry.IsSolid(world.GetBlock(x, y, z))) y--;
            if (random.Next(3) == 0) y = Ground - 1;

            int kind = random.Next(4);
            int cut = random.Next(1, 8);
            Shape(world, x, y, z, (sx, sy, sz) => kind == 0 ? sy < cut : kind == 1 ? sx < cut : kind == 2 ? sy >= cut : sx + sy + sz < cut + 8);
        }

        var feeler = new WorldFeeler(world);
        var slow = new WorldFeeler(world);

        for (int i = 0; i < 3000; i++)
        {
            var point = new Vector3(26f + random.NextSingle() * 50f, Ground - 2f + random.NextSingle() * 50f, 8f + random.NextSingle() * 48f);
            float within = random.Next(4) == 0 ? random.NextSingle() * 3f : 60f;

            AssertRight(slow.SolidAt, point, within, feeler.SolidBelow(point, within), $"at {point} within {within}");
        }
    }

    /// <summary>
    /// A slab in a grid of 64, its top row cut in places. On it a pillar that reaches into one
    /// of the grid's upper sub-chunks and leaves the other three nothing but air, and a second
    /// that ends with the last row under one of those. At the very corner of the grid, a post.
    /// </summary>
    private static VoxelBody Piece(float scale, int seed)
    {
        var body = new VoxelBody("piece", 64, scale);
        var random = new Random(seed);

        static bool High(int x, int z) => x is >= 8 and < 16 && z is >= 8 and < 16;
        static bool Low(int x, int z) => x is >= 40 and < 48 && z is >= 40 and < 48;

        for (int z = 4; z < 60; z++)
        for (int x = 4; x < 60; x++)
        {
            for (int y = 10; y < 15; y++) body.Set(x, y, z, BlockRegistry.Stone);

            int top = High(x, z) ? 40 : Low(x, z) ? VoxelBody.ChunkSize : 15;
            for (int y = 15; y < top; y++) body.Set(x, y, z, BlockRegistry.Stone);
        }

        for (int y = 0; y < 21; y++)
        for (int z = 0; z < 2; z++)
        for (int x = 0; x < 2; x++)
            body.Set(x, y, z, BlockRegistry.Stone);

        for (int i = 0; i < 400; i++)
        {
            int x = random.Next(4, 60);
            int z = random.Next(4, 60);
            if (High(x, z) || Low(x, z)) continue;

            int kind = random.Next(3);
            int cut = random.Next(1, 8);
            body.SetRefinement(x, 14, z, Field((sx, sy, _) => kind == 0 ? sy < cut : kind == 1 ? sx < cut : sy >= cut));
        }

        return body;
    }

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(1f, 0.6f)]
    [InlineData(0.5f, 2.2f)]
    [InlineData(2f, -1.3f)]
    public void ABodyThatStandsUprightAnswersWhatAskingAtEveryStepWould(float scale, float turned)
    {
        VoxelBody body = Piece(scale, seed: 11);
        body.Position = new Vector3(100.3f, 50.7f, -20.1f);
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turned);

        var feeler = new BodyFeeler(body);
        var random = new Random(3);

        for (int i = 0; i < 1500; i++)
        {
            // In the grid and a little around it, from below the slab to above the pillar
            Vector3 point = body.ToWorld(new Vector3(random.NextSingle() * 70f - 3f, random.NextSingle() * 50f + 5f, random.NextSingle() * 70f - 3f));
            float within = random.Next(4) == 0 ? random.NextSingle() * 3f * scale : 80f * scale;

            AssertRight(body.IsSolidAt, point, within, feeler.SolidBelow(point, within), $"at {body.ToLocal(point)} within {within}");
        }
    }

    [Fact]
    public void ABodyThatIsTiltedIsMetAlongTheSlantOfTheWayDown()
    {
        VoxelBody body = Piece(1f, seed: 5);
        body.Position = new Vector3(-40.5f, 60.25f, 12.75f);
        body.Orientation = Quaternion.CreateFromYawPitchRoll(0.4f, 0.3f, -0.2f);

        var feeler = new BodyFeeler(body);
        var random = new Random(9);
        int met = 0;

        for (int i = 0; i < 1500; i++)
        {
            // In the grid and around it, and from inside it too
            Vector3 point = body.ToWorld(new Vector3(random.NextSingle() * 80f - 8f, random.NextSingle() * 60f, random.NextSingle() * 80f - 8f));
            float within = random.Next(4) == 0 ? random.NextSingle() * 4f : 90f;

            float asked = feeler.SolidBelow(point, within);

            AssertRight(body.IsSolidAt, point, within, asked, $"at {body.ToLocal(point)} within {within}");
            if (!float.IsPositiveInfinity(asked)) met++;
        }

        Assert.True(met > 400, $"only {met} of the ways down met the body");
    }

    [Fact]
    public void WhatIsNotUnderAPointIsNotBelowIt()
    {
        VoxelBody body = Piece(1f, seed: 2);
        body.Position = new Vector3(0f, 50f, 0f);

        var upright = new BodyFeeler(body);

        // Beside the grid, below the slab, and too far above it
        Assert.Equal(float.PositiveInfinity, upright.SolidBelow(body.ToWorld(new Vector3(-5.5f, 30f, 20.5f)), 100f));
        Assert.Equal(float.PositiveInfinity, upright.SolidBelow(body.ToWorld(new Vector3(20.5f, 9.5f, 20.5f)), 100f));
        Assert.Equal(float.PositiveInfinity, upright.SolidBelow(body.ToWorld(new Vector3(20.5f, 40f, 20.5f)), 20f));
        Assert.Equal(0f, upright.SolidBelow(body.ToWorld(new Vector3(8.5f, 12f, 8.5f)), 20f));

        // The pillar that ends under a sub-chunk of nothing but air is met at its top
        Assert.Equal(18f, upright.SolidBelow(body.ToWorld(new Vector3(44.5f, 50f, 44.5f)), 100f), 3);

        body.Orientation = Quaternion.CreateFromYawPitchRoll(0f, 0.5f, 0f);
        var tilted = new BodyFeeler(body);

        Assert.Equal(float.PositiveInfinity, tilted.SolidBelow(body.Position + new Vector3(300f, 100f, 0f), 500f));
        Assert.Equal(float.PositiveInfinity, tilted.SolidBelow(body.Position - Vector3.UnitY * 60f, 500f));
        Assert.Equal(0f, tilted.SolidBelow(body.ToWorld(new Vector3(8.5f, 12f, 8.5f)), 20f));
    }

    [Fact]
    public void ABodyIsFoundAsFarBelowAsWasAskedAndNoFurther()
    {
        // One row of voxels in the air, its top four voxels under the point
        var body = new VoxelBody("row", 32, 1f) { Position = new Vector3(5f, 70f, -3f) };
        for (int x = 0; x < 3; x++) body.Set(x, 5, 1, BlockRegistry.Stone);

        var upright = new BodyFeeler(body);
        Vector3 point = body.ToWorld(new Vector3(1.5f, 10f, 1.5f));

        Assert.Equal(4f, upright.SolidBelow(point, 4f), 4);
        Assert.Equal(float.PositiveInfinity, upright.SolidBelow(point, 3.99f));
    }

    [Fact]
    public void ATiltedBodyIsNotMetPastTheEndOfTheWayAsked()
    {
        // One voxel that keeps its lower half, in a body that is tilted
        var body = new VoxelBody("half", 32, 1f) { Position = new Vector3(5f, 70f, -3f) };
        body.Set(10, 10, 10, BlockRegistry.Stone);
        body.SetRefinement(10, 10, 10, Field((_, y, _) => y < 4));
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f);

        var tilted = new BodyFeeler(body);

        // From in the half that is gone, the way down meets the half that is left less than half a metre on
        Vector3 point = body.ToWorld(new Vector3(10.5f, 10.95f, 10.5f));
        float met = tilted.SolidBelow(point, 5f);

        Assert.InRange(met, 0.45f, 0.49f);
        Assert.Equal(met, tilted.SolidBelow(point, met + 0.01f), 4);
        Assert.Equal(float.PositiveInfinity, tilted.SolidBelow(point, met - 0.05f));
    }
}
