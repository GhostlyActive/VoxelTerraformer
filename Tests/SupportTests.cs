using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// What has lost its hold. A block stands as long as blocks lead from it to the bottom of the
/// world, by faces, edges or corners, or through a piece it touches; what a cut leaves without
/// such a way down is found, to the block, and can be taken out of the world as a body.
/// </summary>
public class SupportTests
{
    private const int Height = 96;
    private const int Ground = 40;
    private const int Plenty = 1_000_000;

    /// <summary>
    /// Flat ground with a few things on it: a solid tower, a mast that leans over block by
    /// block so that its blocks meet only at edges, a table on four legs, and a far tower
    /// </summary>
    private sealed class Town : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < worldHeight; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockAt(coord.X * Chunk.Size + x, y, coord.Z * Chunk.Size + z);
        }

        public static byte BlockAt(int x, int y, int z)
        {
            if (y < Ground) return y < 32 ? BlockRegistry.Stone : BlockRegistry.Terrain;

            if (InTower(x, y, z)) return BlockRegistry.Stone;
            if (InMast(x, y, z)) return BlockRegistry.Stone;
            if (InTable(x, y, z)) return BlockRegistry.Stone;

            return BlockRegistry.Air;
        }
    }

    /// <summary>Eight by eight, thirty high, across a chunk border</summary>
    private static bool InTower(int x, int y, int z) => x is >= 28 and < 36 && z is >= 10 and < 18 && y is >= Ground and < Ground + 30;

    /// <summary>One block a row, each a step further east: neighbours share an edge and no face</summary>
    private static bool InMast(int x, int y, int z) => z == 50 && y is >= Ground and < Ground + 12 && x == 10 + (y - Ground);

    /// <summary>A slab on four legs</summary>
    private static bool InTable(int x, int y, int z)
    {
        if (x is < 60 or >= 70 || z is < 60 or >= 70) return false;
        if (y == Ground + 5) return true;

        return y is >= Ground and < Ground + 5 && x is 60 or 69 && z is 60 or 69;
    }

    private static VoxelWorld Build()
    {
        var world = new VoxelWorld(null, new Town(), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(new Vector3(40f, Ground, 40f), 4);
        return world;
    }

    private static IReadOnlyList<LooseGroup> Search(VoxelWorld world, Action<Support> seed, IReadOnlyList<VoxelBody>? pieces = null, int most = Plenty)
    {
        var support = new Support(world, pieces ?? Array.Empty<VoxelBody>(), most);
        seed(support);

        while (!support.Step(4096)) { }

        return support.Loose;
    }

    /// <summary>Takes a level slice out of the world, block by block, and says where</summary>
    private static CellSet Slice(VoxelWorld world, int minX, int maxX, int minZ, int maxZ, int y)
    {
        var cut = new CellSet();

        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            if (!BlockRegistry.IsSolid(world.GetBlock(x, y, z))) continue;

            world.SetBlock(x, y, z, BlockRegistry.Air);
            cut.Add(x, y, z);
        }

        return cut;
    }

    private static int Count(Func<int, int, int, bool> inside, int fromY)
    {
        int count = 0;

        for (int y = fromY; y < Height; y++)
        for (int z = 0; z < 96; z++)
        for (int x = 0; x < 96; x++)
            if (inside(x, y, z)) count++;

        return count;
    }

    [Fact]
    public void NothingIsLooseWhereNothingWasCut()
    {
        VoxelWorld world = Build();

        IReadOnlyList<LooseGroup> loose = Search(world, support =>
        {
            for (int y = Ground; y < Ground + 30; y++) support.SeedWorld(30, y, 12);
            for (int y = Ground; y < Ground + 12; y++) support.SeedWorld(10 + y - Ground, y, 50);
            support.SeedWorld(65, Ground + 5, 65);
        });

        Assert.Empty(loose);
    }

    [Fact]
    public void ATowerCutThroughLosesItsTop()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);

        IReadOnlyList<LooseGroup> loose = Search(world, support => support.SeedWorld(cut));

        LooseGroup group = Assert.Single(loose);
        Assert.Empty(group.Pieces);
        Assert.Equal(Count(InTower, Ground + 13), group.World!.Count);

        // To the block: all of the top, and nothing of the stump or the ground
        Assert.True(group.World.Contains(28, Ground + 13, 10));
        Assert.True(group.World.Contains(35, Ground + 29, 17));
        Assert.False(group.World.Contains(30, Ground + 11, 12));
        Assert.False(group.World.Contains(30, Ground - 1, 12));
    }

    [Fact]
    public void WhatStandsIsSettledAfterAFewBlocks()
    {
        VoxelWorld world = Build();

        // From the tower's roof the way to the bottom of the world is seventy rows: straight down, not through the tower
        var support = new Support(world, Array.Empty<VoxelBody>(), Plenty);
        support.SeedWorld(31, Ground + 29, 13);
        while (!support.Step(4096)) { }

        Assert.Empty(support.Loose);
        Assert.InRange(support.Looked, Ground + 29, Ground + 40);

        // What was found to stand is not walked again: every other block of the roof takes a look or two
        support = new Support(world, Array.Empty<VoxelBody>(), Plenty);
        for (int z = 10; z < 18; z++)
        for (int x = 28; x < 36; x++)
            support.SeedWorld(x, Ground + 29, z);
        while (!support.Step(4096)) { }

        Assert.Empty(support.Loose);
        Assert.InRange(support.Looked, Ground + 29, Ground + 40 + 64 * 3);

        // Under a ledge it goes along the ledge to where the ledge ends, and down from there:
        // a notch through most of the tower, and a seed on its ceiling at the far side
        for (int y = Ground + 10; y < Ground + 13; y++)
        for (int z = 10; z < 18; z++)
        for (int x = 28; x < 35; x++)
            world.SetBlock(x, y, z, BlockRegistry.Air);

        support = new Support(world, Array.Empty<VoxelBody>(), Plenty);
        support.SeedWorld(28, Ground + 13, 10);
        while (!support.Step(4096)) { }

        Assert.Empty(support.Loose);
        Assert.InRange(support.Looked, 20, 200);
    }

    [Fact]
    public void WhatALongSearchFoundStandingIsNotWalkedAgainEither()
    {
        VoxelWorld world = Build();

        // A plate forty by forty in the air, on one pillar under a far corner: from anywhere
        // on it the way down leads across the plate first
        for (int z = 40; z < 80; z++)
        for (int x = -40; x < 0; x++)
            world.SetBlock(x, Ground + 20, z, BlockRegistry.Stone);

        for (int y = Ground; y < Ground + 20; y++) world.SetBlock(-40, y, 40, BlockRegistry.Stone);

        var once = new Support(world, Array.Empty<VoxelBody>(), Plenty);
        once.SeedWorld(-1, Ground + 20, 79);
        while (!once.Step(4096)) { }

        Assert.Empty(once.Loose);
        Assert.True(once.Looked > 600, $"only {once.Looked} blocks: the search has to be a long one for this");

        var twice = new Support(world, Array.Empty<VoxelBody>(), Plenty);
        twice.SeedWorld(-1, Ground + 20, 79);
        twice.SeedWorld(-20, Ground + 20, 60);
        twice.SeedWorld(-5, Ground + 20, 45);
        while (!twice.Step(4096)) { }

        Assert.Empty(twice.Loose);
        Assert.InRange(twice.Looked, once.Looked, once.Looked + 6);
    }

    [Fact]
    public void WhatWentWithOneLooseGroupIsNotTakenAgainByAnother()
    {
        VoxelWorld world = Build();

        // A block in the air, and lying on it a piece of far finer voxels. The piece feels the
        // block under it; the block, asking a whole block's width up, feels nothing of the piece.
        world.SetBlock(50, 70, 50, BlockRegistry.Stone);

        var fine = new VoxelBody("piece", 32, 0.25f) { Position = new Vector3(50.25f, 71f, 50.25f) + new Vector3(4f) };
        fine.Set(0, 0, 0, BlockRegistry.Stone);
        fine.Set(1, 0, 0, BlockRegistry.Stone);
        Assert.True(fine.IsSolidAt(new Vector3(50.3f, 71.1f, 50.3f)));

        IReadOnlyList<LooseGroup> loose = Search(world, support =>
        {
            support.SeedWorld(50, 70, 50);
            support.SeedPiece(fine, All(fine));
        }, new[] { fine });

        // Both are loose, each for itself: the block is in one group only
        Assert.Equal(2, loose.Count);
        Assert.Equal(1, loose.Sum(group => group.World?.Count ?? 0));
        Assert.Equal(2, loose.Sum(group => group.Pieces.Values.Sum(voxels => voxels.Count)));
    }

    [Fact]
    public void APieceDoesNotLieOnTheEmptyHalfOfACutVoxel()
    {
        VoxelWorld world = Build();

        // On the ground a piece whose top row is cut to its lower half, and right over it, grid on grid, another
        VoxelBody lower = Slab(80, Ground, 20, 4, 2, 4);

        byte[] half = SubVoxels.NewEmpty();
        for (int cell = 0; cell < SubVoxels.CellCount; cell++)
            if (cell / SubVoxels.Divisions % SubVoxels.Divisions < 4) half[cell] = 255;

        for (int z = 0; z < 4; z++)
        for (int x = 0; x < 4; x++)
            lower.SetRefinement(x, 1, z, half);

        VoxelBody upper = Slab(80, Ground + 2, 20, 4, 1, 4);

        // Half a block of air is between them: the upper one touches nothing
        LooseGroup group = Assert.Single(Search(world, support => support.SeedPiece(upper, All(upper)), new[] { lower, upper }));
        Assert.Same(upper, group.Pieces.Keys.Single());

        // On the whole row it lies
        for (int z = 0; z < 4; z++)
        for (int x = 0; x < 4; x++)
            lower.SetRefinement(x, 1, z, SubVoxels.NewFull());

        Assert.Empty(Search(world, support => support.SeedPiece(upper, All(upper)), new[] { lower, upper }));
    }

    [Fact]
    public void ABlockAcrossAnEdgeBelongsEvenWhereOtherNeighboursAreWhole()
    {
        VoxelWorld world = Build();

        // In the air: two blocks side by side, and a third that touches the second only along an edge
        world.SetBlock(50, 70, 50, BlockRegistry.Stone);
        world.SetBlock(51, 70, 50, BlockRegistry.Stone);
        world.SetBlock(52, 71, 50, BlockRegistry.Stone);

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(50, 70, 50)));
        Assert.Equal(3, group.World!.Count);
        Assert.True(group.World.Contains(52, 71, 50));
    }

    [Fact]
    public void AWholeBlockDoesNotHoldACutOneAcrossItsGap()
    {
        VoxelWorld world = Build();

        // In the air: a whole block, and over it one of which only the upper half is left
        world.SetBlock(50, 70, 50, BlockRegistry.Stone);
        world.SetBlock(50, 71, 50, BlockRegistry.Stone);
        Shape(world, 50, 71, 50, (_, y, _) => y >= 4);

        // Asked from the whole one: it is alone
        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(50, 70, 50)));
        Assert.Equal(1, group.World!.Count);

        // Asked from both: two groups of one
        IReadOnlyList<LooseGroup> both = Search(world, support =>
        {
            support.SeedWorld(50, 70, 50);
            support.SeedWorld(50, 71, 50);
        });

        Assert.Equal(2, both.Count);
        Assert.All(both, one => Assert.Equal(1, one.World!.Count));

        // With the lower half instead they touch, and are one group of two
        Shape(world, 50, 71, 50, (_, y, _) => y < 4);
        Assert.Equal(2, Assert.Single(Search(world, support => support.SeedWorld(50, 70, 50))).World!.Count);
    }

    [Fact]
    public void WhatStandsNextToACutBlockIsLookedAtProperly()
    {
        VoxelWorld world = Build();

        // A post; its top block keeps only its lower half, and over the gap a block that touches nothing
        for (int y = Ground; y < Ground + 6; y++) world.SetBlock(50, y, 50, BlockRegistry.Stone);
        world.SetBlock(50, Ground + 6, 50, BlockRegistry.Stone);
        Shape(world, 50, Ground + 5, 50, (_, y, _) => y < 4);

        // The post is found standing first, the block over it after: it is loose all the same
        LooseGroup over = Assert.Single(Search(world, support =>
        {
            support.SeedWorld(50, Ground + 5, 50);
            support.SeedWorld(50, Ground + 6, 50);
        }));

        Assert.Equal(1, over.World!.Count);
        Assert.True(over.World.Contains(50, Ground + 6, 50));

        // The other way round: a whole post, and on it a block of which only the upper half is left
        for (int y = Ground; y < Ground + 6; y++) world.SetBlock(55, y, 50, BlockRegistry.Stone);
        world.SetBlock(55, Ground + 6, 50, BlockRegistry.Stone);
        Shape(world, 55, Ground + 6, 50, (_, y, _) => y >= 4);

        LooseGroup half = Assert.Single(Search(world, support =>
        {
            support.SeedWorld(55, Ground + 5, 50);
            support.SeedWorld(55, Ground + 6, 50);
        }));

        Assert.True(half.World!.Contains(55, Ground + 6, 50));
        Assert.False(half.World.Contains(55, Ground + 5, 50));
    }

    [Fact]
    public void ASliverOfABlockHoldsNothing()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);

        // The slice is back, but of every block only a trace: a fill too thin for a single solid cell
        cut.ForEach((x, y, z) =>
        {
            world.SetBlock(x, y, z, BlockRegistry.Stone);

            byte[] trace = SubVoxels.NewEmpty();
            Array.Fill(trace, (byte)60);

            Assert.True(world.TryGetChunk(new ChunkCoord(x >> 5, z >> 5), out Chunk chunk));
            chunk.SetRefinement(x & 31, y, z & 31, trace, Height);
        });

        Assert.Equal(BlockRegistry.Stone, world.GetBlock(30, Ground + 12, 12));

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(cut)));
        Assert.Equal(Count(InTower, Ground + 13), group.World!.Count);
        Assert.False(group.World.Contains(30, Ground + 12, 12));
    }

    [Fact]
    public void WhatIsTooLongToBeOneBodyIsLeftStanding()
    {
        var world = new VoxelWorld(null, new Level(), viewDistanceChunks: 24, worldHeight: Height);
        world.EnsureAround(new Vector3(0f, Ground, 0f), 22);

        // A beam in the air, longer than the largest grid a body can have
        const int half = VoxelBody.MaxSize / 2 + 20;
        for (int x = -half; x < half; x++) world.SetBlock(x, 70, 0, BlockRegistry.Stone);

        Assert.Empty(Search(world, support => support.SeedWorld(0, 70, 0)));

        // Cut to a length a body can have, it is loose
        world.SetBlock(-200, 70, 0, BlockRegistry.Air);
        world.SetBlock(200, 70, 0, BlockRegistry.Air);

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(0, 70, 0)));
        Assert.Equal(399, group.World!.Count);
    }

    /// <summary>Nothing but level ground</summary>
    private sealed class Level : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
            => Array.Fill(blocks, BlockRegistry.Stone, 0, Chunk.Size * Chunk.Size * Ground);
    }

    [Fact]
    public void ATowerCutIntoButNotThroughStands()
    {
        VoxelWorld world = Build();

        // All of a slice but one block in a corner
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);
        world.SetBlock(35, Ground + 12, 17, BlockRegistry.Stone);

        Assert.Empty(Search(world, support => support.SeedWorld(cut)));
    }

    [Fact]
    public void BlocksThatMeetAtAnEdgeHoldOnToEachOther()
    {
        VoxelWorld world = Build();

        // The mast stands although no two of its blocks share a face
        Assert.Empty(Search(world, support => support.SeedWorld(21, Ground + 11, 50)));

        // Without one block the rest above it has nothing left
        var cut = new CellSet();
        world.SetBlock(14, Ground + 4, 50, BlockRegistry.Air);
        cut.Add(14, Ground + 4, 50);

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(cut)));
        Assert.Equal(7, group.World!.Count);
        Assert.True(group.World.Contains(15, Ground + 5, 50));
        Assert.False(group.World.Contains(13, Ground + 3, 50));
    }

    [Fact]
    public void BlocksThatMeetAtACornerHoldOnToEachOther()
    {
        VoxelWorld world = Build();

        // A block that touches the tower's top corner with one of its own and nothing else
        world.SetBlock(36, Ground + 30, 18, BlockRegistry.Stone);
        Assert.Empty(Search(world, support => support.SeedWorld(36, Ground + 30, 18)));

        // One further out it touches nothing
        world.SetBlock(38, Ground + 30, 18, BlockRegistry.Stone);
        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(38, Ground + 30, 18)));
        Assert.Equal(1, group.World!.Count);
    }

    [Fact]
    public void ATableStandsOnOneLegAndFallsWithoutAny()
    {
        VoxelWorld world = Build();
        var cut = new CellSet();

        foreach ((int x, int z) in new[] { (60, 60), (69, 60), (60, 69) })
        {
            world.SetBlock(x, Ground + 2, z, BlockRegistry.Air);
            cut.Add(x, Ground + 2, z);
        }

        // Three legs cut through: what is left of them hangs on the slab, and the slab stands on the fourth
        Assert.Empty(Search(world, support => support.SeedWorld(cut)));

        world.SetBlock(69, Ground + 2, 69, BlockRegistry.Air);
        cut.Add(69, Ground + 2, 69);

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(cut)));

        // The slab and the two blocks of each leg above the cut
        Assert.Equal(100 + 4 * 2, group.World!.Count);
    }

    [Fact]
    public void WhatIsTooMuchToFallIsLeftStanding()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);
        int top = Count(InTower, Ground + 13);

        Assert.Empty(Search(world, support => support.SeedWorld(cut), most: top - 1));
        Assert.Single(Search(world, support => support.SeedWorld(cut), most: top));
    }

    [Fact]
    public void WhatLeadsOutOfTheLoadedWorldIsLeftStanding()
    {
        var world = new VoxelWorld(null, new Town(), viewDistanceChunks: 5, worldHeight: Height);
        world.EnsureAround(new Vector3(8f, Ground, 8f), 0);

        // The tower straddles the border of the only chunk there is: its top leads into what is not loaded
        CellSet cut = Slice(world, 28, 31, 10, 17, Ground + 12);

        Assert.Empty(Search(world, support => support.SeedWorld(cut)));
    }

    [Fact]
    public void ALoosePartComesOutCleanAfterManySearchesThatFoundEverythingStanding()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);

        // First the table and the ground far from the tower, which stand; then the cut
        IReadOnlyList<LooseGroup> loose = Search(world, support =>
        {
            for (int z = 60; z < 70; z++)
            for (int x = 60; x < 70; x++)
                support.SeedWorld(x, Ground + 5, z);

            for (int x = 0; x < 90; x += 3) support.SeedWorld(x, Ground - 1, 80);

            support.SeedWorld(cut);
        });

        CellSet top = Assert.Single(loose).World!;
        Assert.Equal(Count(InTower, Ground + 13), top.Count);

        // Only the tower's own cubes: nothing of where the other searches went
        Assert.All(top.Cubes, cube => Assert.True(cube.X is 0 or 1 && cube.Z == 0, $"a cube at {cube} came along"));
        Assert.Equal(2, top.CubesAcross);
    }

    [Fact]
    public void TheSearchCanBeDoneInSmallSteps()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);

        var support = new Support(world, Array.Empty<VoxelBody>(), Plenty);
        support.SeedWorld(cut);

        int steps = 0;
        while (!support.Step(7)) steps++;

        Assert.True(steps > 100, $"only {steps} steps");
        Assert.Equal(Count(InTower, Ground + 13), Assert.Single(support.Loose).World!.Count);
    }

    [Fact]
    public void ACutThroughABlockPartsWhatItLeavesOnEitherSide()
    {
        VoxelWorld world = Build();

        // Two blocks of the mast one over the other: the lower keeps only its lower half, the upper
        // only its upper quarter. Between them is air, though both blocks are still there.
        world.SetBlock(14, Ground + 4, 50, BlockRegistry.Stone);
        world.SetBlock(14, Ground + 5, 50, BlockRegistry.Stone);
        world.SetBlock(15, Ground + 5, 50, BlockRegistry.Air);
        Shape(world, 14, Ground + 4, 50, (_, y, _) => y < 4);
        Shape(world, 14, Ground + 5, 50, (_, y, _) => y >= 6);

        // What is above now starts with the block right over the cut one, face on face
        world.SetBlock(14, Ground + 6, 50, BlockRegistry.Stone);

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(14, Ground + 5, 50)));
        Assert.True(group.World!.Contains(14, Ground + 5, 50));
        Assert.True(group.World.Contains(14, Ground + 6, 50));
        Assert.False(group.World.Contains(14, Ground + 4, 50));

        // With the gap closed from below they hold again
        Shape(world, 14, Ground + 4, 50, (_, _, _) => true);
        Shape(world, 14, Ground + 5, 50, (_, _, _) => true);
        Assert.Empty(Search(world, support => support.SeedWorld(14, Ground + 5, 50)));
    }

    private static void Shape(VoxelWorld world, int x, int y, int z, Func<int, int, int, bool> solid)
    {
        byte[] field = SubVoxels.NewEmpty();

        for (int sz = 0; sz < SubVoxels.Divisions; sz++)
        for (int sy = 0; sy < SubVoxels.Divisions; sy++)
        for (int sx = 0; sx < SubVoxels.Divisions; sx++)
            if (solid(sx, sy, sz)) SubVoxels.Set(field, sx, sy, sz, 255f);

        Assert.True(world.TryGetChunk(new ChunkCoord(x >> 5, z >> 5), out Chunk chunk));
        chunk.SetRefinement(x & 31, y, z & 31, field, Height);
    }

    [Fact]
    public void AFrustumSaysWhereItCutThrough()
    {
        VoxelWorld world = Build();

        // Level through the tower from the west, a few rows high
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 15.5f, 14f), Vector3.UnitX, Vector3.UnitY);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 0.4f, 0.08f, 0.3f, 40f);

        var cut = new CellSet();
        Assert.True(world.CarveInside(volume, 60f, cut));
        Assert.True(cut.Count > 0);

        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(cut)));

        // Everything above the cut went, down to the row the upper face ran through; the stump stands
        Assert.True(group.World!.Contains(30, Ground + 29, 12));
        Assert.True(group.World.Contains(35, Ground + 25, 17));
        Assert.False(group.World.Contains(30, Ground + 5, 12));

        for (int y = Ground; y < Ground + 30; y++)
            if (BlockRegistry.IsSolid(world.GetBlock(30, y, 12)))
                Assert.Equal(y > Ground + 15, group.World.Contains(30, y, 12));
    }

    [Fact]
    public void LooseBlocksLeaveTheWorldAsABodyAndComeBack()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);
        CellSet top = Assert.Single(Search(world, support => support.SeedWorld(cut))).World!;

        // One of its blocks is of another material, and the set names a place where nothing is
        world.SetBlock(33, Ground + 20, 15, BlockRegistry.Terrain);
        var withAir = new CellSet();
        withAir.UnionWith(top);
        withAir.Add(40, Ground + 20, 15);

        VoxelBody body = world.CopyOut(withAir, "loose")!;
        Assert.Equal(top.Count, body.CountSolid());
        Assert.Equal(BlockRegistry.Terrain, body.Get(33 - 0, Ground + 20 - 32, 15));
        Assert.Equal(BlockRegistry.Stone, body.Get(32 - 0, Ground + 20 - 32, 15));

        // The copy stands where the blocks stand, and the world still has them
        Assert.True(body.IsSolidAt(new Vector3(28.5f, Ground + 13.5f, 10.5f)));
        Assert.True(body.IsSolidAt(new Vector3(35.5f, Ground + 29.5f, 17.5f)));
        Assert.False(body.IsSolidAt(new Vector3(30.5f, Ground + 11.5f, 12.5f)));
        Assert.Equal(BlockRegistry.Stone, world.GetBlock(30, Ground + 20, 12));

        var meshedAgain = new List<(ChunkCoord Coord, int Low, int High)>();
        world.ChunkDirty += (coord, low, high, _) => meshedAgain.Add((coord, low, high));

        VoxelWorld.KeptSlabs kept = world.Clear(top);

        for (int y = Ground + 13; y < Ground + 30; y++)
            Assert.Equal(BlockRegistry.Air, world.GetBlock(30, y, 12));

        // Both columns the tower stands in are meshed again, over the rows that changed
        Assert.Contains(meshedAgain, column => column.Coord.X == 0 && column.Coord.Z == 0 && column.Low <= Ground + 13 && column.High >= Ground + 29);
        Assert.Contains(meshedAgain, column => column.Coord.X == 1 && column.Coord.Z == 0 && column.Low <= Ground + 13 && column.High >= Ground + 29);

        Assert.Equal(BlockRegistry.Stone, world.GetBlock(30, Ground + 11, 12));
        Assert.Equal(BlockRegistry.Terrain, world.GetBlock(30, Ground - 1, 12));

        world.Restore(kept);

        for (int y = Ground; y < Ground + 30; y++)
            Assert.Equal(y == Ground + 12 ? BlockRegistry.Air : BlockRegistry.Stone, world.GetBlock(30, y, 12));
    }

    [Fact]
    public void LooseBlocksTakeTheirShapesAlong()
    {
        VoxelWorld world = Build();
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);
        Shape(world, 30, Ground + 13, 12, (_, y, _) => y >= 4);

        CellSet top = Assert.Single(Search(world, support => support.SeedWorld(cut))).World!;
        VoxelBody body = world.CopyOut(top, "loose")!;

        Assert.False(body.IsSolidAt(new Vector3(30.5f, Ground + 13.25f, 12.5f)));
        Assert.True(body.IsSolidAt(new Vector3(30.5f, Ground + 13.75f, 12.5f)));

        VoxelWorld.KeptSlabs kept = world.Clear(top);
        Assert.False(world.TryGetRefinement(30, Ground + 13, 12, out _));

        world.Restore(kept);
        Assert.True(world.TryGetRefinement(30, Ground + 13, 12, out _));
    }

    // --- Pieces ---

    /// <summary>A block of stone as a body on the world's grid, with its lower corner at a place</summary>
    private static VoxelBody Slab(int x, int y, int z, int wide, int high, int deep)
    {
        var body = new VoxelBody("piece", 32, 1f) { Position = new Vector3(x + 16f, y + 16f, z + 16f) };

        for (int by = 0; by < high; by++)
        for (int bz = 0; bz < deep; bz++)
        for (int bx = 0; bx < wide; bx++)
            body.Set(bx, by, bz, BlockRegistry.Stone);

        return body;
    }

    private static CellSet All(VoxelBody body)
    {
        var voxels = new CellSet();

        for (int y = 0; y < body.Size; y++)
        for (int z = 0; z < body.Size; z++)
        for (int x = 0; x < body.Size; x++)
            if (BlockRegistry.IsSolid(body.Get(x, y, z))) voxels.Add(x, y, z);

        return voxels;
    }

    [Fact]
    public void APieceOnTheGroundStandsAndOneInTheAirDoesNot()
    {
        VoxelWorld world = Build();

        VoxelBody down = Slab(80, Ground, 20, 4, 3, 4);
        VoxelBody up = Slab(80, Ground + 10, 40, 4, 3, 4);
        var pieces = new[] { down, up };

        IReadOnlyList<LooseGroup> loose = Search(world, support =>
        {
            support.SeedPiece(down, All(down));
            support.SeedPiece(up, All(up));
        }, pieces);

        LooseGroup group = Assert.Single(loose);
        Assert.Null(group.World);
        Assert.Equal(4 * 3 * 4, Assert.Single(group.Pieces).Value.Count);
        Assert.Same(up, group.Pieces.Keys.Single());
    }

    [Fact]
    public void APieceHoldsOnToWhatItTouchesSideways()
    {
        VoxelWorld world = Build();

        // Against the tower's east wall, well above the ground
        VoxelBody beside = Slab(36, Ground + 20, 12, 3, 2, 3);
        Assert.Empty(Search(world, support => support.SeedPiece(beside, All(beside)), new[] { beside }));

        // A block's width away it touches nothing
        VoxelBody apart = Slab(37, Ground + 20, 12, 3, 2, 3);
        Assert.Single(Search(world, support => support.SeedPiece(apart, All(apart)), new[] { apart }));
    }

    [Fact]
    public void APieceThatSharesACellWithTheWorldTouchesIt()
    {
        VoxelWorld world = Build();

        // One voxel, exactly where a block of the mast is. The mast's blocks meet only at edges:
        // next to any face of that block there is air, and only the cell itself has the world in it
        VoxelBody inTheMast = Slab(16, Ground + 6, 50, 1, 1, 1);
        Assert.Equal(BlockRegistry.Stone, world.GetBlock(16, Ground + 6, 50));

        Assert.Empty(Search(world, support => support.SeedPiece(inTheMast, All(inTheMast)), new[] { inTheMast }));

        inTheMast.Position += Vector3.UnitZ * 3f;
        Assert.Single(Search(world, support => support.SeedPiece(inTheMast, All(inTheMast)), new[] { inTheMast }));
    }

    [Fact]
    public void APieceOnAPieceStandsAsLongAsThatOneDoes()
    {
        VoxelWorld world = Build();

        VoxelBody lower = Slab(80, Ground, 20, 4, 3, 4);
        VoxelBody upper = Slab(81, Ground + 3, 21, 2, 2, 2);

        Assert.Empty(Search(world, support => support.SeedPiece(upper, All(upper)), new[] { lower, upper }));

        // Lifted off the ground, the lower one takes the upper one along: one group, two pieces
        lower.Position += Vector3.UnitY * 5f;
        upper.Position += Vector3.UnitY * 5f;

        LooseGroup group = Assert.Single(Search(world, support => support.SeedPiece(upper, All(upper)), new[] { lower, upper }));
        Assert.Equal(2, group.Pieces.Count);
        Assert.Equal(4 * 3 * 4, group.Pieces[lower].Count);
        Assert.Equal(2 * 2 * 2, group.Pieces[upper].Count);
    }

    [Fact]
    public void WhatStandsOnALooseTopGoesWithIt()
    {
        VoxelWorld world = Build();
        VoxelBody onTheRoof = Slab(30, Ground + 30, 12, 2, 2, 2);

        Assert.Empty(Search(world, support => support.SeedPiece(onTheRoof, All(onTheRoof)), new[] { onTheRoof }));

        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);
        LooseGroup group = Assert.Single(Search(world, support => support.SeedWorld(cut), new[] { onTheRoof }));

        Assert.Equal(Count(InTower, Ground + 13), group.World!.Count);
        Assert.Equal(8, group.Pieces[onTheRoof].Count);
    }

    [Fact]
    public void ALooseTopThatAPieceHoldsStaysUp()
    {
        VoxelWorld world = Build();

        // A piece through the gap: it stands on the stump and the top rests on it
        CellSet cut = Slice(world, 28, 35, 10, 17, Ground + 12);
        VoxelBody prop = Slab(30, Ground + 12, 12, 2, 1, 2);

        Assert.Empty(Search(world, support => support.SeedWorld(cut), new[] { prop }));

        // The same piece moved out of the gap holds nothing
        prop.Position += new Vector3(40f, 0f, 0f);
        Assert.Single(Search(world, support => support.SeedWorld(cut), new[] { prop }));
    }

    [Fact]
    public void APieceTurnedAgainstTheGridStillTouchesTheGroundItLiesOn()
    {
        VoxelWorld world = Build();

        VoxelBody turned = Slab(80, Ground, 20, 6, 2, 6);
        turned.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f);

        // Turned about its grid's middle, which is far from the blocks: wherever they got to, they lie on the ground or just in it
        Vector3 corner = turned.ToWorld(new Vector3(0.5f, 0.5f, 0.5f));
        turned.Position += Vector3.UnitY * (Ground + 0.5f - corner.Y);

        Assert.Empty(Search(world, support => support.SeedPiece(turned, All(turned)), new[] { turned }));

        turned.Position += Vector3.UnitY * 3f;
        Assert.Single(Search(world, support => support.SeedPiece(turned, All(turned)), new[] { turned }));
    }

    [Fact]
    public void APartOfAPieceComesOutAsABodyOfItsOwnAndGoesBack()
    {
        // Two blocks of stone with air between them, in one grid
        VoxelBody body = Slab(80, Ground, 20, 3, 3, 3);
        for (int y = 10; y < 12; y++)
        for (int z = 20; z < 22; z++)
        for (int x = 4; x < 6; x++)
            body.Set(x, y, z, BlockRegistry.Terrain);

        var upper = new CellSet();
        for (int y = 10; y < 12; y++)
        for (int z = 20; z < 22; z++)
        for (int x = 4; x < 6; x++)
            upper.Add(x, y, z);

        Assert.True(body.HoldsMoreThan(upper.Count));
        Assert.False(body.HoldsMoreThan(27 + 8));

        var all = new CellSet();
        body.AddSolid(all);
        Assert.Equal(27 + 8, all.Count);
        Assert.True(all.Contains(0, 0, 0));
        Assert.True(all.Contains(5, 11, 21));
        Assert.False(all.Contains(3, 0, 0));

        // One voxel of the upper part is cut to its lower half
        byte[] half = SubVoxels.NewEmpty();
        for (int cell = 0; cell < SubVoxels.CellCount; cell++)
            if (cell / SubVoxels.Divisions % SubVoxels.Divisions < 4) half[cell] = 255;

        body.SetRefinement(5, 11, 21, half);

        VoxelBody part = body.CopyOut(upper)!;
        Assert.Equal(8, part.CountSolid());
        Assert.True(part.IsSolidAt(body.ToWorld(new Vector3(4.5f, 10.5f, 20.5f))));
        Assert.False(part.IsSolidAt(body.ToWorld(new Vector3(1.5f, 1.5f, 1.5f))));
        Assert.True(part.IsSolidAt(body.ToWorld(new Vector3(5.5f, 11.25f, 21.5f))));
        Assert.False(part.IsSolidAt(body.ToWorld(new Vector3(5.5f, 11.75f, 21.5f))));

        VoxelBody.KeptParts kept = body.Clear(upper);
        Assert.Equal(27, body.CountSolid());
        Assert.False(body.IsSolidAt(body.ToWorld(new Vector3(4.5f, 10.5f, 20.5f))));
        Assert.False(body.TryGetRefinement(5, 11, 21, out _));
        Assert.Equal(0, body.RefinementCount);

        body.Restore(kept);
        Assert.Equal(27 + 8, body.CountSolid());
        Assert.Equal(BlockRegistry.Terrain, body.Get(4, 10, 20));
        Assert.True(body.TryGetRefinement(5, 11, 21, out _));

        // A voxel a cut left only a trace of is not counted: nothing can hold on to it
        body.Set(10, 10, 10, BlockRegistry.Stone);
        byte[] trace = SubVoxels.NewEmpty();
        Array.Fill(trace, (byte)60);
        body.SetRefinement(10, 10, 10, trace);

        Assert.Equal(27 + 8 + 1, body.CountSolid());
        Assert.False(body.HoldsMoreThan(27 + 8));
        Assert.True(body.HoldsMoreThan(27 + 7));
    }

    [Fact]
    public void APartKeepsThePlaceAndTheTurnOfThePieceItCameFrom()
    {
        VoxelBody body = Slab(80, Ground, 20, 3, 3, 3);
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 2f, 0.5f)), 0.8f);

        var corner = new CellSet();
        corner.Add(2, 2, 2);

        VoxelBody part = body.CopyOut(corner)!;

        Assert.True(part.IsSolidAt(body.ToWorld(new Vector3(2.5f, 2.5f, 2.5f))));
        Assert.False(part.IsSolidAt(body.ToWorld(new Vector3(1.5f, 2.5f, 2.5f))));
        Assert.Equal(body.Orientation, part.Orientation);
    }

    [Fact]
    public void TheReachOfATurnedBodyHoldsAllOfItAndLittleElse()
    {
        VoxelBody body = Slab(80, Ground, 20, 6, 2, 6);
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.3f, 1f, 0.2f)), 0.9f);
        body.Position = new Vector3(200f, 90f, -40f);

        (Vector3 min, Vector3 max) = body.WorldReach();

        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 point = body.ToWorld(new Vector3((corner & 1) * 6f, (corner >> 1 & 1) * 2f, (corner >> 2) * 6f));

            Assert.InRange(point.X, min.X, max.X);
            Assert.InRange(point.Y, min.Y, max.Y);
            Assert.InRange(point.Z, min.Z, max.Z);
        }

        // To the sub-chunk: the box of one turned cube of 32, not that of the body's whole grid
        Assert.True(Vector3.Distance(min, max) <= 32f * 3f + 0.01f, $"the reach is {Vector3.Distance(min, max)} across");

        // A body with nothing in it reaches nowhere
        var empty = new VoxelBody("piece", 32, 1f) { Position = new Vector3(5f, 6f, 7f) };
        Assert.Equal((empty.Position, empty.Position), empty.WorldReach());
    }

    [Fact]
    public void TheVoxelsNearAVolumesFacesAreTheShellOrAllOfWhatIsInside()
    {
        // A block of stone that a frame looks into from the west: the frame's faces pass through its middle
        VoxelBody body = Slab(40, 40, 40, 20, 20, 20);
        CameraPose pose = CameraPose.FromLook(new Vector3(20f, 50f, 50f), Vector3.UnitX, Vector3.UnitY);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 0.15f, 0.15f, 0.3f, 60f);

        var shell = new CellSet();
        body.NearFaces(volume, 0f, shell);

        var thick = new CellSet();
        body.NearFaces(volume, 2.5f, thick);

        var inside = new CellSet();
        body.NearFaces(volume, 0f, inside, inside: true);

        Assert.True(shell.Count > 0);
        Assert.True(thick.Count > shell.Count * 2, $"{thick.Count} against {shell.Count}");
        Assert.True(inside.Count > shell.Count, $"{inside.Count} against {shell.Count}");

        // The voxel the frame looks straight at is well inside; one in the far corner is well outside
        Assert.True(inside.Contains(10, 10, 10));
        Assert.False(shell.Contains(10, 10, 10));
        Assert.False(thick.Contains(10, 10, 10));
        Assert.False(inside.Contains(0, 19, 19));
        Assert.False(thick.Contains(0, 19, 19));

        // The shell is what lies within a voxel's half diagonal of a face; the thick one reaches further out
        shell.ForEach((x, y, z) => Assert.InRange(volume.SignedDistance(body.ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f))), -0.87f, 0.87f));
        thick.ForEach((x, y, z) => Assert.InRange(volume.SignedDistance(body.ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f))), -3.37f, 3.37f));

        int furtherOut = 0;
        thick.ForEach((x, y, z) => furtherOut += volume.SignedDistance(body.ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f))) < -2f ? 1 : 0);
        Assert.True(furtherOut > 0);

        // A frame that holds a whole sub-chunk of a larger body: no face comes near that one,
        // and all of it is named only when what is inside is asked for
        var large = new VoxelBody("piece", 64, 1f) { Position = new Vector3(100f, 100f, 100f) };
        for (int y = 0; y < 64; y++)
        for (int z = 0; z < 64; z++)
        for (int x = 0; x < 64; x++)
            if ((x + y + z) % 3 == 0) large.Set(x, y, z, BlockRegistry.Stone);

        CameraPose wide = CameraPose.FromLook(new Vector3(20f, 100f, 100f), Vector3.UnitX, Vector3.UnitY);
        FrustumVolume all = FrustumVolume.FromPose(wide, 2f, 2f, 0.3f, 400f);

        var nearFaces = new CellSet();
        large.NearFaces(all, 0f, nearFaces);
        Assert.Equal(0, nearFaces.Count);

        var everything = new CellSet();
        large.NearFaces(all, 0f, everything, inside: true);
        Assert.Equal(large.CountSolid(), everything.Count);
    }

    [Fact]
    public void ACopySaysWhichOfItsVoxelsTheFrameWentThrough()
    {
        VoxelWorld world = Build();

        // Into the ground and the tower's foot from the west
        CameraPose pose = CameraPose.FromLook(new Vector3(6f, Ground + 6f, 14f), Vector3.Normalize(new Vector3(1f, -0.15f, 0.05f)), Vector3.UnitY);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 0.3f, 0.3f, 0.3f, 45f);

        var noted = new CellSet();
        VoxelBody copy = world.CopyInside(volume, "photo", 30f, noted)!;
        Assert.True(noted.Count > 100, $"only {noted.Count}");

        // What was noted is what the copy has on the frame's faces, named in the copy's own grid
        var found = new CellSet();
        copy.NearFaces(volume, 0f, found);

        Assert.Equal(found.Count, noted.Count);
        noted.ForEach((x, y, z) => Assert.True(found.Contains(x, y, z), $"{x} {y} {z} is not on a face"));
        noted.ForEach((x, y, z) => Assert.True(BlockRegistry.IsSolid(copy.Get(x, y, z))));

        // The same away from the world's corner, where the copy's grid starts chunks further on:
        // the table from the west
        CameraPose atTheTable = CameraPose.FromLook(new Vector3(42f, Ground + 4f, 65f), Vector3.UnitX, Vector3.UnitY);
        FrustumVolume across = FrustumVolume.FromPose(atTheTable, 0.12f, 0.12f, 0.3f, 40f);

        var notedThere = new CellSet();
        VoxelBody table = world.CopyInside(across, "photo", 60f, notedThere)!;
        Assert.NotEqual((0, 0, 0), table.ColorOrigin);
        Assert.True(notedThere.Count > 10, $"only {notedThere.Count}");

        var foundThere = new CellSet();
        table.NearFaces(across, 0f, foundThere);

        Assert.Equal(foundThere.Count, notedThere.Count);
        notedThere.ForEach((x, y, z) => Assert.True(foundThere.Contains(x, y, z), $"{x} {y} {z} is not on a face of the table's copy"));

        // A copy of the copy, through a narrower frame and with the first one turned and moved
        copy.Orientation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.2f, 1f, 0.1f)), 0.7f);
        copy.Position += new Vector3(3f, 40f, -2f);

        // Aimed at where the first frame went through it, from thirty metres off
        Vector3 aim = Vector3.Zero;
        noted.ForEach((x, y, z) => aim = copy.ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f)));

        CameraPose second = CameraPose.FromLook(aim - new Vector3(30f, 0f, 0f), Vector3.UnitX, Vector3.UnitY);
        FrustumVolume narrow = FrustumVolume.FromPose(second, 0.12f, 0.12f, 0.3f, 80f);

        var notedAgain = new CellSet();
        VoxelBody again = copy.CopyInside(narrow, 200f, notedAgain)!;
        Assert.True(notedAgain.Count > 20, $"only {notedAgain.Count}");

        var foundAgain = new CellSet();
        again.NearFaces(narrow, 0f, foundAgain);

        Assert.Equal(foundAgain.Count, notedAgain.Count);
        notedAgain.ForEach((x, y, z) => Assert.True(foundAgain.Contains(x, y, z), $"{x} {y} {z} is not on a face of the second copy"));
    }

    // --- The underside ---

    [Fact]
    public void TheUndersideIsWhatLooksDownWithNothingInFrontOfIt()
    {
        VoxelBody body = Slab(0, 0, 0, 4, 3, 4);

        List<Vector3> coarse = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(16, coarse.Count);
        Assert.All(coarse, point => Assert.Equal(0f, point.Y, 4));
        Assert.Contains(coarse, point => Vector3.Distance(point, new Vector3(0.5f, 0f, 0.5f)) < 1e-4f);

        List<Vector3> fine = body.Underside(-Vector3.UnitY, fine: true);
        Assert.Equal(64, fine.Count);
        Assert.Contains(fine, point => Vector3.Distance(point, new Vector3(0.0625f, 0f, 0.9375f)) < 1e-4f);

        // A hollow from below is an underside too, further up
        body.Set(1, 0, 1, BlockRegistry.Air);
        coarse = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(16, coarse.Count);
        Assert.Contains(coarse, point => Vector3.Distance(point, new Vector3(1.5f, 1f, 1.5f)) < 1e-4f);
    }

    [Fact]
    public void TheUndersideOfATurnedBodyIsTheSideThatIsDownNow()
    {
        VoxelBody body = Slab(0, 0, 0, 4, 3, 4);

        // On its side: the body's +X looks down
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f);
        Assert.True(body.DirectionToWorld(Vector3.UnitX).Y < -0.99f);

        List<Vector3> points = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(3 * 4, points.Count);
        Assert.All(points, point => Assert.Equal(4f, point.X, 4));

        // Tilted, three sides look down at once
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 0f, 1f)), 0.7f);
        points = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(4 * 4 + 3 * 4 + 3 * 4, points.Count);
    }

    [Fact]
    public void TheUndersideOfACutVoxelIsWhereItsCellsEnd()
    {
        var body = new VoxelBody("piece", 32, 1f);
        body.Set(5, 5, 5, BlockRegistry.Stone);

        // Only the upper half is left, and of that only the western half
        byte[] field = SubVoxels.NewEmpty();
        for (int sz = 0; sz < SubVoxels.Divisions; sz++)
        for (int sy = 4; sy < SubVoxels.Divisions; sy++)
        for (int sx = 0; sx < 4; sx++)
            SubVoxels.Set(field, sx, sy, sz, 255f);

        body.SetRefinement(5, 5, 5, field);

        Vector3 point = Assert.Single(body.Underside(-Vector3.UnitY, fine: false));
        Assert.Equal(5.5f, point.Y, 4);

        // Fine: two quarters have something over them, two have not
        List<Vector3> fine = body.Underside(-Vector3.UnitY, fine: true);
        Assert.Equal(2, fine.Count);
        Assert.All(fine, quarter => Assert.Equal(5.25f, quarter.X, 4));
        Assert.All(fine, quarter => Assert.Equal(5.5f, quarter.Y, 4));

        // A whole voxel on top of the cut one has room under it, and is felt there too
        body.Set(5, 6, 5, BlockRegistry.Stone);
        List<Vector3> both = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(2, both.Count);
        Assert.Contains(both, face => MathF.Abs(face.Y - 6f) < 1e-4f);
        Assert.Contains(both, face => MathF.Abs(face.Y - 5.5f) < 1e-4f);
    }

    [Fact]
    public void ABodyOfNothingButRockHasItsUndersideOnItsLowestLayer()
    {
        VoxelWorld world = Build();

        // A slab of the deep rock, one block throughout: the body holds no array for it
        var rock = new CellSet();
        for (int y = 0; y < 32; y++)
        for (int z = 0; z < 32; z++)
        for (int x = 0; x < 32; x++)
            rock.Add(x, y, z);

        VoxelBody body = world.CopyOut(rock, "rock")!;
        Assert.Equal(0, body.MemoryBytes);
        Assert.Equal(32 * 32 * 32, body.CountSolid());

        var all = new CellSet();
        body.AddSolid(all);
        Assert.Equal(32 * 32 * 32, all.Count);

        List<Vector3> points = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(32 * 32, points.Count);
        Assert.All(points, point => Assert.Equal(0f, point.Y, 4));

        // And on its side the layer that is down then
        body.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);
        Assert.True(body.DirectionToWorld(Vector3.UnitZ).Y < -0.99f);

        points = body.Underside(-Vector3.UnitY, fine: false);
        Assert.Equal(32 * 32, points.Count);
        Assert.All(points, point => Assert.Equal(32f, point.Z, 4));
    }

    [Fact]
    public void AFeelerKnowsTheWorldDownToTheCellsOfACutBlock()
    {
        VoxelWorld world = Build();
        var feeler = new WorldFeeler(world);

        Assert.True(feeler.SolidAt(new Vector3(30.5f, Ground + 5.5f, 12.5f)));
        Assert.False(feeler.SolidAt(new Vector3(40.5f, Ground + 5.5f, 12.5f)));
        Assert.True(feeler.SolidAt(new Vector3(-3.5f, Ground - 0.5f, -70.5f)));
        Assert.False(feeler.SolidAt(new Vector3(30.5f, -0.5f, 12.5f)));
        Assert.False(feeler.SolidAt(new Vector3(30.5f, Height + 0.5f, 12.5f)));

        // Where nothing is loaded, nothing is solid
        Assert.False(feeler.SolidAt(new Vector3(5000.5f, 10.5f, 12.5f)));

        // A block cut to its lower half is solid there and not above; the feeler is told of the cut
        Shape(world, 30, Ground + 29, 12, (_, y, _) => y < 4);
        feeler.LookAfresh();

        Assert.True(feeler.SolidAt(new Vector3(30.5f, Ground + 29.25f, 12.5f)));
        Assert.False(feeler.SolidAt(new Vector3(30.5f, Ground + 29.75f, 12.5f)));
        Assert.True(feeler.SolidAt(new Vector3(31.5f, Ground + 29.75f, 12.5f)));
    }

    // --- The set of voxels ---

    [Fact]
    public void ASetOfVoxelsKnowsWhatItHoldsOnEitherSideOfZero()
    {
        var set = new CellSet();

        Assert.True(set.Add(-1, 5, -33));
        Assert.True(set.Add(0, 5, 0));
        Assert.True(set.Add(31, 5, 31));
        Assert.False(set.Add(0, 5, 0));

        Assert.Equal(3, set.Count);
        Assert.True(set.Contains(-1, 5, -33));
        Assert.False(set.Contains(-1, 5, -32));
        Assert.False(set.Contains(1, 5, 0));
        // Two cubes, with one between them along z
        Assert.Equal(2, set.Cubes.Count);
        Assert.Equal(3, set.CubesAcross);

        var seen = new List<(int, int, int)>();
        set.ForEach((x, y, z) => seen.Add((x, y, z)));
        Assert.Equal(new[] { (-1, 5, -33), (0, 5, 0), (31, 5, 31) }, seen.OrderBy(voxel => voxel.Item1));

        var other = new CellSet();
        other.Add(0, 5, 0);
        other.Add(100, 5, 0);
        set.UnionWith(other);
        Assert.Equal(4, set.Count);
        Assert.True(set.Contains(100, 5, 0));

        // Taking the last voxel out of a cube leaves the cube until it is trimmed away
        Assert.True(set.Remove(-1, 5, -33));
        Assert.False(set.Remove(-1, 5, -33));
        Assert.False(set.Contains(-1, 5, -33));
        Assert.Equal(3, set.Count);
        Assert.Equal(3, set.Cubes.Count);

        set.Trim();
        Assert.Equal(2, set.Cubes.Count);
        Assert.True(set.Contains(31, 5, 31));
        Assert.True(set.Contains(100, 5, 0));

        // Moved by whole cubes, it holds the same voxels as seen from a grid that starts further on
        set.ShiftByCubes(-3, 1, 2);
        Assert.Equal(3, set.Count);
        Assert.True(set.Contains(31 - 96, 5 + 32, 31 + 64));
        Assert.True(set.Contains(100 - 96, 5 + 32, 64));
        Assert.False(set.Contains(31, 5, 31));
        set.ShiftByCubes(3, -1, -2);
        Assert.True(set.Contains(31, 5, 31));

        // Emptied, it holds nothing and spans nothing, but is ready to be filled again
        set.Empty();
        Assert.Equal(0, set.Count);
        Assert.Equal(0, set.CubesAcross);
        Assert.False(set.Contains(31, 5, 31));

        int seenAfter = 0;
        set.ForEach((_, _, _) => seenAfter++);
        Assert.Equal(0, seenAfter);

        Assert.True(set.Add(31, 5, 31));
        Assert.Equal(1, set.Count);
        Assert.Equal(1, set.CubesAcross);
    }
}
