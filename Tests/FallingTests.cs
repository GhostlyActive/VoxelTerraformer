using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.MathTools;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// What nothing holds falls, and lies where it comes down. A tower whose middle a photograph
/// took drops its top onto its stump; a print put down in mid-air goes to the ground; what
/// stood on either goes with it. And taking back what the camera did puts it all back, block
/// for block.
/// </summary>
public class FallingTests
{
    private const int Height = 128;
    private const int Ground = 40;
    private const float Frame = 1f / 60f;
    private const float Gravity = 18f;
    private const float Reach = 60f;
    private const float Near = 0.3f;

    /// <summary>Flat ground with a solid tower on it, eight by eight and thirty high</summary>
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

            return InTower(x, y, z) ? BlockRegistry.Stone : BlockRegistry.Air;
        }
    }

    private static bool InTower(int x, int y, int z) => x is >= 28 and < 36 && z is >= 10 and < 18 && y is >= Ground and < Ground + 30;

    private sealed class Yard : IBodyHost, IDisposable
    {
        public VoxelWorld World { get; } = new(null, new Town(), viewDistanceChunks: 6, worldHeight: Height);
        public List<VoxelBody> All { get; } = new();
        public Falling Falling { get; }
        public List<Landing> Landings { get; } = new();
        public List<VoxelBody> Loosened { get; } = new();
        public List<(Vector3 At, byte Block, float Size)> Crumbs { get; } = new();

        /// <summary>Frames the meshing of new bodies is to take: until then nothing may have left the world</summary>
        public int MeshFrames { get; set; }

        public Yard(bool loaded = true)
        {
            if (loaded) World.EnsureAround(new Vector3(40f, Ground, 40f), 5);

            Falling = new Falling(this, _ => MeshFrames-- <= 0);
            Falling.Landed += Landings.Add;
            Falling.CameLoose += Loosened.Add;
            Falling.Crumbled += (at, block, size) => Crumbs.Add((at, block, size));
        }

        /// <summary>Every body let go of for good, in the scene or only made ready for it: its meshes are freed with that</summary>
        public List<VoxelBody> LetGoOf { get; } = new();

        public IReadOnlyList<VoxelBody> Bodies => All;
        public void AddBody(VoxelBody body) => All.Add(body);
        public void WithdrawBody(VoxelBody body) => All.Remove(body);
        public void Dispose() => World.Dispose();

        public void RemoveBody(VoxelBody body)
        {
            All.Remove(body);
            LetGoOf.Add(body);
        }

        /// <summary>Lets time pass until nothing is looked at or falling any more</summary>
        public void Settle(float atMost = 20f)
        {
            for (int frame = 0; frame < atMost / Frame && Falling.Busy; frame++) Falling.Update(Frame, Gravity);

            Assert.False(Falling.Busy, "still busy");
        }

        public void Run(int frames)
        {
            for (int frame = 0; frame < frames; frame++) Falling.Update(Frame, Gravity);
        }

        public bool SolidAt(float x, float y, float z)
            => World.GetSubVoxel((int)MathF.Floor(x * 8f), (int)MathF.Floor(y * 8f), (int)MathF.Floor(z * 8f)) != 0;

        /// <summary>Is the world what it was built as, in and around the tower?</summary>
        public void AssertUntouched()
        {
            for (int y = 0; y < Ground + 40; y++)
            for (int z = 0; z < 40; z++)
            for (int x = 0; x < 60; x++)
            {
                Assert.Equal(Town.BlockAt(x, y, z), World.GetBlock(x, y, z));
                Assert.False(World.TryGetRefinement(x, y, z, out _), $"a cut block is left at {x} {y} {z}");
            }
        }
    }

    /// <summary>Stone in a grid of its own that lies on the world's: blocks from a corner, so many wide, high and deep</summary>
    private static VoxelBody Slab(int x, int y, int z, int wide, int high, int deep, int size = 32)
    {
        var body = new VoxelBody("slab", size, 1f) { Position = new Vector3(x, y, z) + new Vector3(size * 0.5f) };
        Fill(body, 0, 0, 0, wide, high, deep);
        return body;
    }

    private static void Fill(VoxelBody body, int x, int y, int z, int wide, int high, int deep)
    {
        for (int by = y; by < y + high; by++)
        for (int bz = z; bz < z + deep; bz++)
        for (int bx = x; bx < x + wide; bx++)
            body.Set(bx, by, bz, BlockRegistry.Stone);
    }

    /// <summary>Height of the lower corner of a body's grid: where a slab's underside is</summary>
    private static float Floor(VoxelBody body) => body.ToWorld(Vector3.Zero).Y;

    /// <summary>
    /// Puts pieces down where they are, as a print would: seen from the west at a height, level,
    /// through a frame that is in the air unless it is held low
    /// </summary>
    private static Photograph.Placement Put(Yard yard, float eyeHeight, params VoxelBody[] pieces)
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, eyeHeight, 44f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Placement placement = Photograph.Placement.Put(yard, pieces, pose, pose, 0.3f, Near, 40f, Reach);

        yard.Falling.Placed(placement, pieces);
        return placement;
    }

    /// <summary>The same from the east, through a frame that ends just short of the tower's wall</summary>
    private static Photograph.Placement PutBesideTheTower(Yard yard, float eyeHeight, float tanHalf, params VoxelBody[] pieces)
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(70f, eyeHeight, 13f), -Vector3.UnitX, Vector3.UnitY);
        Photograph.Placement placement = Photograph.Placement.Put(yard, pieces, pose, pose, tanHalf, Near, 33.5f, Reach);

        yard.Falling.Placed(placement, pieces);
        return placement;
    }

    /// <summary>The frame of a photograph taken level through the tower from the west, a few rows high</summary>
    private static FrustumVolume ThroughTheTower(float height = 15.5f)
    {
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + height, 14f), Vector3.UnitX, Vector3.UnitY);
        return FrustumVolume.FromPose(pose, 0.4f, 0.08f, Near, 40f);
    }

    private static Photograph.Hole Cut(Yard yard, FrustumVolume volume)
    {
        Photograph.Hole hole = Photograph.Hole.Carve(yard, volume, Reach);
        yard.Falling.CutOut(hole);
        return hole;
    }

    // --- Pieces ---

    [Fact]
    public void APieceInTheAirFallsToTheGroundAndLiesOnIt()
    {
        using var yard = new Yard();
        VoxelBody slab = Slab(76, Ground + 18, 42, 4, 2, 4);

        Put(yard, Ground + 19f, slab);
        Assert.True(yard.Falling.Has(slab));

        yard.Settle();

        Assert.Equal(Ground, Floor(slab), 4);
        Assert.Equal(76f, slab.ToWorld(Vector3.Zero).X, 4);
        Assert.False(yard.Falling.IsFalling(slab));

        Assert.Same(slab, Assert.Single(yard.Loosened));
        Landing landing = Assert.Single(yard.Landings);
        Assert.Same(slab, landing.Body);
        Assert.Equal(18f, landing.Fell, 1);
        Assert.Equal(Ground, landing.At.Y, 2);
        Assert.InRange(landing.At.X, 77.5f, 78.5f);

        // It fell as things fall: faster and faster, to about the speed eighteen metres give
        Assert.InRange(landing.Speed, 0.9f * MathF.Sqrt(2f * Gravity * 18f), 1.1f * MathF.Sqrt(2f * Gravity * 18f));
    }

    [Fact]
    public void AFallTakesTheTimeAFallTakes()
    {
        using var yard = new Yard();
        VoxelBody slab = Slab(76, Ground + 18, 42, 4, 2, 4);
        Put(yard, Ground + 19f, slab);

        // Half a second in it has gone about a quarter of g, and it moves at about half of g
        yard.Run(30);
        Assert.True(yard.Falling.IsFalling(slab));
        Assert.InRange(Ground + 18 - Floor(slab), 1.6f, 2.9f);
        Assert.InRange(-yard.Falling.VelocityOf(slab).Y, 7.5f, 9.5f);

        yard.Settle();
        Assert.Equal(Vector3.Zero, yard.Falling.VelocityOf(slab));
    }

    [Fact]
    public void APieceThatStandsOnTheGroundStays()
    {
        using var yard = new Yard();

        // Tall enough to stand in the frame, which ends a little above the ground
        VoxelBody pillar = Slab(76, Ground, 42, 3, 9, 3);
        Put(yard, Ground + 7.5f, pillar);

        yard.Settle();

        Assert.Equal(Ground, Floor(pillar), 4);
        Assert.Empty(yard.Loosened);
        Assert.Empty(yard.Landings);
    }

    [Fact]
    public void APieceComesDownOnAPieceThatLiesThere()
    {
        using var yard = new Yard();

        VoxelBody lower = Slab(76, Ground + 6, 42, 6, 3, 6);
        Put(yard, Ground + 12f, lower);
        yard.Settle();
        Assert.Equal(Ground, Floor(lower), 4);

        VoxelBody upper = Slab(78, Ground + 14, 44, 2, 2, 2);
        Put(yard, Ground + 15f, upper);
        yard.Settle();

        Assert.Equal(Ground + 3f, Floor(upper), 4);
        Assert.Equal(Ground, Floor(lower), 4);
    }

    [Fact]
    public void WhatLiesOnAPieceThatFallsGoesDownWithIt()
    {
        using var yard = new Yard();

        VoxelBody lower = Slab(76, Ground + 10, 42, 6, 3, 6);
        VoxelBody upper = Slab(78, Ground + 13, 44, 2, 2, 2);
        Put(yard, Ground + 13f, lower, upper);

        yard.Settle();

        Assert.Equal(Ground, Floor(lower), 4);
        Assert.Equal(Ground + 3f, Floor(upper), 4);
        Assert.Equal(2, yard.Landings.Count);
    }

    [Fact]
    public void ATurnedPieceComesDownOnItsLowestCorner()
    {
        using var yard = new Yard();

        VoxelBody slab = Slab(70, Ground + 14, 38, 6, 2, 6);
        slab.Orientation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 0.3f, 0.6f)), 0.5f);

        // Turned about the middle of its grid, well away from its blocks: back over the same spot, in the air
        slab.Position += new Vector3(78f, Ground + 15f, 44f) - slab.ToWorld(new Vector3(3f, 1f, 3f));

        Put(yard, Ground + 15f, slab);
        yard.Settle();

        float lowest = float.MaxValue;
        for (int corner = 0; corner < 8; corner++)
            lowest = MathF.Min(lowest, slab.ToWorld(new Vector3((corner & 1) * 6f, (corner >> 1 & 1) * 2f, (corner >> 2) * 6f)).Y);

        // On the ground by its lowest corner, to a few centimetres, and nowhere in it
        Assert.InRange(lowest, Ground - 0.06f, Ground + 0.05f);

        for (int z = 0; z < 6; z++)
        for (int x = 0; x < 6; x++)
        {
            Vector3 centre = slab.ToWorld(new Vector3(x + 0.5f, 0.5f, z + 0.5f));
            Assert.False(yard.SolidAt(centre.X, centre.Y, centre.Z));
        }
    }

    [Fact]
    public void APieceComesDownOnTheCellsOfACutBlock()
    {
        using var yard = new Yard();

        // A block on the ground of which only the lower half is left
        yard.World.SetBlock(78, Ground, 44, BlockRegistry.Stone);
        byte[] half = SubVoxels.NewEmpty();
        for (int sz = 0; sz < SubVoxels.Divisions; sz++)
        for (int sy = 0; sy < 4; sy++)
        for (int sx = 0; sx < SubVoxels.Divisions; sx++)
            SubVoxels.Set(half, sx, sy, sz, 255f);

        Assert.True(yard.World.TryGetChunk(new ChunkCoord(78 >> 5, 44 >> 5), out Chunk chunk));
        chunk.SetRefinement(78 & 31, Ground, 44 & 31, half, Height);

        VoxelBody slab = Slab(77, Ground + 12, 43, 3, 1, 3);
        Put(yard, Ground + 12.5f, slab);
        yard.Settle();

        Assert.Equal(Ground + 0.5f, Floor(slab), 4);
    }

    [Fact]
    public void OnlyThePartOfAPieceThatNothingHoldsFalls()
    {
        using var yard = new Yard();

        // One grid, two things: a pillar on the ground, and a block in the air beside it
        VoxelBody both = Slab(76, Ground, 42, 3, 9, 3);
        Fill(both, 8, 12, 0, 2, 2, 2);

        Put(yard, Ground + 7.5f, both);
        yard.Settle();

        // The pillar is what it was; the block is a piece of its own now, and lies on the ground
        Assert.Equal(3 * 9 * 3, both.CountSolid());
        Assert.Equal(Ground, Floor(both), 4);

        VoxelBody part = Assert.Single(yard.All, body => body != both);
        Assert.Equal(8, part.CountSolid());
        Assert.True(part.IsSolidAt(new Vector3(84.5f, Ground + 0.5f, 42.5f)));
        Assert.True(part.IsSolidAt(new Vector3(85.5f, Ground + 1.5f, 43.5f)));
        Assert.False(part.IsSolidAt(new Vector3(84.5f, Ground + 2.5f, 42.5f)));
        Assert.True(yard.Falling.Has(part));
    }

    [Fact]
    public void ALargePieceIsLookedAtWhereTheFrameCutIt()
    {
        using var yard = new Yard();

        // Too large to be looked at all over: a block of ground, and well above it a part that hangs free
        VoxelBody large = Slab(60, Ground, 30, 60, 30, 60, size: 64);
        Fill(large, 20, 40, 20, 3, 3, 3);
        Assert.True(large.HoldsMoreThan(100_000));

        // Where the frame cut it is known from the photograph: the hanging part ended on the frame
        var onFrame = new CellSet();
        onFrame.Add(21, 42, 21);
        onFrame.Add(0, 0, 0);

        CameraPose pose = CameraPose.FromLook(new Vector3(40f, Ground + 100f, 60f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Placement placement = Photograph.Placement.Put(yard, new[] { large }, pose, pose, 0.1f, Near, 10f, Reach);
        yard.Falling.Placed(placement, new[] { large }, piece => piece == large ? onFrame : null);
        yard.Settle();

        // The part came down onto the block, and the block lies where it lay
        VoxelBody part = Assert.Single(yard.All, body => body != large);
        Assert.Equal(27, part.CountSolid());
        Assert.Equal(Ground, Floor(large), 4);
        Assert.Equal(10f, Assert.Single(yard.Landings).Fell, 2);

        // Without that knowledge, and with the frame nowhere near, nothing of it is looked at
        using var other = new Yard();
        VoxelBody again = Slab(60, Ground, 30, 60, 30, 60, size: 64);
        Fill(again, 20, 40, 20, 3, 3, 3);

        placement = Photograph.Placement.Put(other, new[] { again }, pose, pose, 0.1f, Near, 10f, Reach);
        other.Falling.Placed(placement, new[] { again });
        other.Settle();

        Assert.Same(again, Assert.Single(other.All));
        Assert.Empty(other.Landings);
    }

    [Fact]
    public void TakingAPrintBackUndoesWhatFellOfIt()
    {
        using var yard = new Yard();

        VoxelBody both = Slab(76, Ground, 42, 3, 9, 3);
        Fill(both, 8, 12, 0, 2, 2, 2);
        Vector3 home = both.Position;

        Photograph.Placement placement = Put(yard, Ground + 7.5f, both);
        yard.Settle();
        Assert.Equal(2, yard.All.Count);

        // As the game does it: first what fell goes back, then the print
        yard.Falling.Undo(placement);
        placement.TakeBack();
        yard.Falling.TakenBack(placement);
        yard.Settle();

        Assert.Empty(yard.All);
        Assert.Equal(3 * 9 * 3 + 8, both.CountSolid());
        Assert.Equal(BlockRegistry.Stone, both.Get(8, 12, 0));
        Assert.Equal(home, both.Position);
        Assert.Equal(0, yard.Falling.Count);
    }

    [Fact]
    public void TakingAPrintBackInMidFallBringsItBackToo()
    {
        using var yard = new Yard();

        VoxelBody slab = Slab(76, Ground + 18, 42, 4, 2, 4);
        Vector3 home = slab.Position;

        Photograph.Placement placement = Put(yard, Ground + 19f, slab);
        yard.Run(30);
        Assert.True(yard.Falling.IsFalling(slab));
        Assert.True(slab.Position.Y < home.Y - 1f);

        yard.Falling.Undo(placement);
        placement.TakeBack();
        yard.Falling.TakenBack(placement);

        Assert.Equal(home, slab.Position);
        Assert.False(yard.Falling.Busy && yard.Falling.InTheAir > 0);
        Assert.Empty(yard.All);
    }

    // --- The world ---

    [Fact]
    public void ATowerCutThroughDropsItsTopOntoItsStump()
    {
        using var yard = new Yard();

        Cut(yard, ThroughTheTower());

        // The moment after the cut everything still stands: the top is looked at first
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(30, Ground + 25, 12));
        Assert.Empty(yard.All);

        yard.Settle();

        VoxelBody top = Assert.Single(yard.All);
        Assert.Equal("loose", top.Name);

        // Nothing of the top is left in the world, and the stump is what the cut left of it
        for (int y = Ground + 18; y < Ground + 30; y++)
            Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, y, 12));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(30, Ground + 10, 12));

        // The frame opens upwards and downwards away from the eye: the gap is narrowest at the
        // near wall, a little over three metres, and that is how far the top comes down
        Landing landing = Assert.Single(yard.Landings);
        Assert.InRange(landing.Fell, 2.9f, 3.6f);
        Assert.InRange(landing.Width, 9f, 12f);

        // It lies on the stump: solid where it came down to, and in none of the stump's blocks
        Assert.True(top.IsSolidAt(new Vector3(30.5f, Ground + 20.5f, 12.5f)));
        Assert.False(top.IsSolidAt(new Vector3(30.5f, Ground + 28.5f, 12.5f)));

        for (int z = 10; z < 18; z++)
        for (int x = 28; x < 36; x++)
        for (int y = Ground; y < Ground + 16; y++)
            if (BlockRegistry.IsSolid(yard.World.GetBlock(x, y, z)) && !yard.World.TryGetRefinement(x, y, z, out _))
                Assert.False(top.IsSolidAt(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f)), $"the top is in the stump at {x} {y} {z}");
    }

    [Fact]
    public void NothingLeavesTheWorldBeforeItsBodyIsMeshed()
    {
        using var yard = new Yard { MeshFrames = 12 };

        Cut(yard, ThroughTheTower());

        // The search is through after a frame or two, the meshing is not
        yard.Run(8);
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(30, Ground + 25, 12));
        Assert.Empty(yard.All);
        Assert.Empty(yard.Loosened);

        yard.Settle();
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 25, 12));
        Assert.Single(yard.All);
    }

    [Fact]
    public void ACutBesideTheTowerLeavesItStanding()
    {
        using var yard = new Yard();

        // The same frame, held so low that it goes through the ground in front of the tower and through its foot
        Cut(yard, ThroughTheTower(height: -3f));
        yard.Settle();

        Assert.Empty(yard.All);
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(30, Ground + 25, 12));
    }

    [Fact]
    public void PuttingBackWhatWasCutPutsTheTopBackToo()
    {
        using var yard = new Yard();

        Photograph.Hole hole = Cut(yard, ThroughTheTower());
        yard.Settle();
        Assert.Single(yard.All);

        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Empty(yard.All);
        Assert.Equal(0, yard.Falling.Count);
        yard.AssertUntouched();
    }

    [Fact]
    public void PuttingBackWhatWasCutWhileTheTopFallsPutsItBackToo()
    {
        using var yard = new Yard();

        Photograph.Hole hole = Cut(yard, ThroughTheTower());

        // Looked at, let go, and on its way down
        for (int frame = 0; frame < 600 && yard.Falling.InTheAir == 0; frame++) yard.Run(1);
        yard.Run(10);
        Assert.Equal(1, yard.Falling.InTheAir);

        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Empty(yard.All);
        yard.AssertUntouched();
    }

    [Fact]
    public void PuttingBackWhatWasCutBeforeTheTopIsLetGoLeavesItWhereItIs()
    {
        using var yard = new Yard { MeshFrames = 1000 };

        Photograph.Hole hole = Cut(yard, ThroughTheTower());
        yard.Run(20);

        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);

        // The body that was being meshed for the top is let go of: nobody will ask for it again
        Assert.Equal("loose", Assert.Single(yard.LetGoOf).Name);

        yard.MeshFrames = 0;
        yard.Settle();

        Assert.Empty(yard.All);
        yard.AssertUntouched();
    }

    [Fact]
    public void OnlyWhatSetItOffUndoesWhatFell()
    {
        using var yard = new Yard();

        Photograph.Hole hole = Cut(yard, ThroughTheTower());
        yard.Settle();

        // Somebody else's hole: nothing goes back for it
        yard.Falling.Undo(Photograph.Hole.Carve(yard, ThroughTheTower(height: 60f), Reach));
        Assert.Single(yard.All);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 25, 12));

        yard.Falling.Undo(hole);
        Assert.Empty(yard.All);
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(30, Ground + 25, 12));
    }

    [Fact]
    public void APieceInTheAirHoldsNothingUpWhateverItPasses()
    {
        using var yard = new Yard();

        // Over the roof and a block out from the tower's east wall: it touches nothing, and falls along the wall
        VoxelBody first = Slab(36, Ground + 36, 12, 2, 2, 2);
        PutBesideTheTower(yard, Ground + 37f, 0.3f, first);

        for (int frame = 0; frame < 600 && Floor(first) > Ground + 24f; frame++) yard.Run(1);
        Assert.True(yard.Falling.IsFalling(first));
        Assert.InRange(Floor(first), Ground + 10f, Ground + 24f);

        // Beside the wall now, where a piece at rest would hold on to it. A second piece is put
        // on top of it, on its outer half: that one touches the first and nothing else.
        VoxelBody second = Slab(37, 0, 12, 1, 4, 2);
        second.Position += Vector3.UnitY * (Floor(first) + 2f);

        // Through a narrow frame held a little higher: a print makes room for itself, and the
        // first piece is not to be what makes way
        PutBesideTheTower(yard, Floor(first) + 4.2f, 0.05f, second);
        Assert.Equal(8, first.CountSolid());

        yard.Settle();

        // Both are on the ground, one on the other
        Assert.Equal(Ground, Floor(first), 4);
        Assert.Equal(Ground + 2f, Floor(second), 1);
    }

    [Fact]
    public void WhatStandsOnTheTopOfTheTowerComesDownWithIt()
    {
        using var yard = new Yard();

        // A piece on the roof, put there by hand long ago: it is one of the pieces that obey gravity
        VoxelBody onTheRoof = Slab(30, Ground + 30, 12, 2, 2, 2);
        yard.AddBody(onTheRoof);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { onTheRoof }, Array.Empty<VoxelBody>()), new[] { onTheRoof });

        Photograph.Hole hole = Cut(yard, ThroughTheTower());
        yard.Settle();

        Assert.Equal(2, yard.All.Count);
        Assert.Equal(2, yard.Landings.Count);

        float fell = yard.Landings.Single(landing => landing.Body != onTheRoof).Fell;
        Assert.Equal(Ground + 30f - fell, Floor(onTheRoof), 1);

        // And back up with it
        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Same(onTheRoof, Assert.Single(yard.All));
        Assert.Equal(Ground + 30f, Floor(onTheRoof), 4);
        yard.AssertUntouched();
    }

    [Fact]
    public void ASecondCutWhileTheFirstIsStillLookedAtLosesNothing()
    {
        using var yard = new Yard { MeshFrames = 1000 };

        // The first cut is still waiting for its top to be meshed when the second comes, higher up
        Cut(yard, ThroughTheTower());
        yard.Run(20);
        Assert.Empty(yard.All);

        yard.MeshFrames = 0;
        Photograph.Hole second = Cut(yard, ThroughTheTower(height: 24f));
        yard.Settle();

        // Two parts fell: the middle onto the stump, the top onto the middle
        Assert.Equal(2, yard.All.Count);
        Assert.Equal(2, yard.Landings.Count);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 20, 12));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 28, 12));

        // Undoing the second cut puts back its own top and the first one's middle. The first cut
        // is still there, so what it left without a hold comes down again as one part.
        yard.Falling.Undo(second);
        second.Fill();
        yard.Falling.FilledIn(second);
        yard.Settle();

        VoxelBody top = Assert.Single(yard.All);
        Assert.True(top.IsSolidAt(new Vector3(30.5f, Ground + 22.5f, 12.5f)));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 28, 12));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(30, Ground + 10, 12));
    }

    [Fact]
    public void APieceWhoseFootingIsCutAwayFromUnderItFalls()
    {
        using var yard = new Yard();

        // A post of three blocks, well away from the tower, and on it a piece, put there long ago
        for (int y = Ground; y < Ground + 3; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);

        VoxelBody onThePost = Slab(47, Ground + 3, 59, 3, 2, 3);
        yard.AddBody(onThePost);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { onThePost }, Array.Empty<VoxelBody>()), new[] { onThePost });

        // A thin frame from far off takes the post's two upper blocks whole, and ends a little
        // over their top: under the piece, which it does not touch
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 1.8f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        FrustumVolume volume = FrustumVolume.FromPose(pose, 0.3f, 0.02f, Near, 60f);

        Photograph.Hole hole = Photograph.Hole.Carve(yard, volume, preciseReach: 10f);
        Assert.Empty(hole.Cut);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 2, 60));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 1, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground, 60));

        yard.Falling.CutOut(hole);
        yard.Settle();

        // It came down onto what is left of the post
        Assert.Equal(Ground + 1f, Floor(onThePost), 4);
        Assert.Equal(2f, Assert.Single(yard.Landings).Fell, 2);
    }

    [Fact]
    public void APieceInMidFallWaitsWhileTheGroundIsGone()
    {
        using var yard = new Yard();

        VoxelBody slab = Slab(76, Ground + 30, 42, 4, 2, 4);
        Put(yard, Ground + 31f, slab);

        for (int frame = 0; frame < 600 && !yard.Falling.IsFalling(slab); frame++) yard.Run(1);
        yard.Run(10);
        Assert.True(yard.Falling.IsFalling(slab));

        // The player is suddenly far away, and the world here is let go of chunk by chunk
        for (int frame = 0; frame < 60; frame++) yard.World.UpdateStreaming(new Vector3(20000f, Ground, 20000f));
        Assert.False(yard.World.TryGetChunk(new ChunkCoord(2, 1), out _));

        float waitsAt = Floor(slab);
        yard.Run(240);
        Assert.Equal(waitsAt, Floor(slab), 4);
        Assert.True(yard.Falling.IsFalling(slab));

        // Back again, it goes on down and lands
        yard.World.EnsureAround(new Vector3(40f, Ground, 40f), 5);
        yard.Settle();
        Assert.Equal(Ground, Floor(slab), 4);
    }

    // --- What is too small to fall ---

    [Fact]
    public void AFewLooseBlocksCrumbleInsteadOfFalling()
    {
        using var yard = new Yard();

        // A post with a short arm at its top, well away from the tower
        for (int y = Ground; y < Ground + 8; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);
        for (int x = 49; x < 49 + Falling.FewestToFall - 4; x++) yard.World.SetBlock(x, Ground + 7, 60, BlockRegistry.Terrain);

        // A thin frame takes the post's middle: what is left above are its three top blocks and the arm, one block too few to fall
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 4.3f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.3f, 0.02f, Near, 60f), preciseReach: 10f);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 4, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground + 7, 60));

        yard.Falling.CutOut(hole);
        yard.Settle();

        // No body, no fall: the blocks are gone from the world, each as a crumb of what it was
        Assert.Empty(yard.All);
        Assert.Empty(yard.Loosened);
        Assert.Empty(yard.Landings);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 7, 60));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(50, Ground + 7, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground + 2, 60));

        Assert.Equal(Falling.FewestToFall - 1, yard.Crumbs.Count);
        Assert.Contains(yard.Crumbs, crumb => crumb.Block == BlockRegistry.Terrain && Vector3.Distance(crumb.At, new Vector3(50.5f, Ground + 7.5f, 60.5f)) < 1e-3f);
        Assert.Contains(yard.Crumbs, crumb => crumb.Block == BlockRegistry.Stone && Vector3.Distance(crumb.At, new Vector3(48.5f, Ground + 7.5f, 60.5f)) < 1e-3f);
        Assert.All(yard.Crumbs, crumb => Assert.Equal(1f, crumb.Size));

        // Put back, they are in the world again
        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground + 7, 60));
        Assert.Equal(BlockRegistry.Terrain, yard.World.GetBlock(50, Ground + 7, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground + 4, 60));
    }

    [Fact]
    public void OneBlockMoreAndItFalls()
    {
        using var yard = new Yard();

        for (int y = Ground; y < Ground + 8; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);
        for (int x = 49; x < 49 + Falling.FewestToFall - 3; x++) yard.World.SetBlock(x, Ground + 7, 60, BlockRegistry.Terrain);

        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 4.3f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        yard.Falling.CutOut(Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.3f, 0.02f, Near, 60f), preciseReach: 10f));
        yard.Settle();

        VoxelBody fallen = Assert.Single(yard.All);
        Assert.Equal(Falling.FewestToFall, fallen.CountSolid());
        Assert.Empty(yard.Crumbs);
        Assert.Single(yard.Landings);
    }

    [Fact]
    public void ASmallPartOfAPieceCrumblesAndAPieceThatIsSmallCrumblesWhole()
    {
        using var yard = new Yard();

        // A pillar on the ground with a bit hanging in the air beside it, in one grid; and a second, tiny piece in the air
        VoxelBody both = Slab(76, Ground, 42, 3, 9, 3);
        Fill(both, 8, 12, 0, 2, 1, 2);
        VoxelBody tiny = Slab(80, Ground + 6, 47, 1, 2, 1);
        tiny.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f);

        Photograph.Placement placement = Put(yard, Ground + 7.5f, both, tiny);
        yard.Settle();

        // The bit is gone from the pillar's grid, the tiny piece from the scene; nothing fell
        Assert.Equal(3 * 9 * 3, both.CountSolid());
        Assert.Same(both, Assert.Single(yard.All));
        Assert.False(yard.Falling.Has(tiny));
        Assert.Empty(yard.Landings);
        Assert.Equal(4 + 2, yard.Crumbs.Count);
        Assert.Contains(yard.Crumbs, crumb => Vector3.Distance(crumb.At, new Vector3(84.5f, Ground + 12.5f, 42.5f)) < 1e-3f);
        Assert.Contains(yard.Crumbs, crumb => Vector3.Distance(crumb.At, tiny.ToWorld(new Vector3(0.5f, 1.5f, 0.5f))) < 1e-3f);

        // Taken back, both are whole again: the print is what it was
        yard.Falling.Undo(placement);
        Assert.Equal(3 * 9 * 3 + 4, both.CountSolid());
        Assert.Contains(tiny, yard.All);
        Assert.True(yard.Falling.Has(tiny));

        placement.TakeBack();
        yard.Falling.TakenBack(placement);
        Assert.Empty(yard.All);
        Assert.Equal(2, tiny.CountSolid());
    }

    [Fact]
    public void OfManyLoosePartsTheLargestFallAndTheRestCrumble()
    {
        using var yard = new Yard();

        // A row of posts, each with a block of its own size on top: more of them than one cut lets fall
        const int posts = Falling.MostToFall + 6;
        for (int i = 0; i < posts; i++)
        {
            int x = 44 + i % 10 * 5;
            int z = 50 + i / 10 * 6;

            for (int y = Ground; y < Ground + 4; y++) yard.World.SetBlock(x, y, z, BlockRegistry.Stone);

            // Thirty blocks and up: the further on, the larger
            for (int top = 0; top < 30 + i; top++)
                yard.World.SetBlock(x + top % 2, Ground + 4 + top / 4, z + top / 2 % 2, BlockRegistry.Stone);
        }

        // One level cut through all the posts, under their tops
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 2.3f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        yard.Falling.CutOut(Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.6f, 0.012f, Near, 100f), preciseReach: 5f));
        yard.Settle();

        // Each top came loose with the block of its post the cut left under it: 31 blocks and up.
        // Two dozen bodies, and they are the largest: the six smallest went as crumbs, of which
        // a part shows about a dozen, every second of its blocks or every third.
        Assert.Equal(Falling.MostToFall, yard.All.Count);
        Assert.Equal(Falling.MostToFall, yard.Landings.Count);
        Assert.Equal(31 + 6, yard.All.Min(body => body.CountSolid()));
        Assert.Equal(16 + 16 + 17 + 17 + 18 + 12, yard.Crumbs.Count);

        // No top is left in the air
        for (int i = 0; i < posts; i++)
            Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(44 + i % 10 * 5, Ground + 4, 50 + i / 10 * 6));
    }

    [Fact]
    public void ACutSomewhereElseDoesNotForgetWhatAnEarlierOneLeftHanging()
    {
        using var yard = new Yard { MeshFrames = 1000 };

        // A post with a block on top, well away from the tower
        for (int y = Ground; y < Ground + 4; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);
        for (int top = 0; top < 12; top++) yard.World.SetBlock(48 + top % 2, Ground + 4 + top / 4, 60 + top / 2 % 2, BlockRegistry.Stone);

        // The tower is cut through; its top still waits to be meshed when the post is cut, far from it
        Cut(yard, ThroughTheTower());
        yard.Run(20);
        Assert.Empty(yard.All);

        yard.MeshFrames = 0;
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 2.3f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        yard.Falling.CutOut(Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.3f, 0.012f, Near, 60f), preciseReach: 5f));
        yard.Settle();

        // Both came down
        Assert.Equal(2, yard.All.Count);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 25, 12));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 5, 60));

        // The body that was being meshed for the tower's top when the second cut came was let go of
        Assert.Single(yard.LetGoOf);
    }

    [Fact]
    public void APieceThatWaitsToBeLetGoStaysInTheSceneWhenTheCameraActsAgain()
    {
        using var yard = new Yard { MeshFrames = 1000 };

        // A piece in the air and the tower cut through, one right after the other: both are
        // found loose, and both wait for the body of the tower's top to be meshed
        VoxelBody slab = Slab(76, Ground + 18, 42, 4, 2, 4);
        Put(yard, Ground + 19f, slab);
        Cut(yard, ThroughTheTower());
        yard.Run(30);

        Assert.Same(slab, Assert.Single(yard.All));
        Assert.Equal(Ground + 18f, Floor(slab), 4);

        // The camera acts once more, somewhere else: what was made ready is let go of, the piece is not
        for (int y = Ground; y < Ground + 4; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 2.3f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        yard.Falling.CutOut(Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.3f, 0.012f, Near, 60f), preciseReach: 5f));

        Assert.Same(slab, Assert.Single(yard.All));
        Assert.Equal("loose", Assert.Single(yard.LetGoOf).Name);

        yard.MeshFrames = 0;
        yard.Settle();

        // Everything came down in the end: the piece, and the tower's top
        Assert.Contains(slab, yard.All);
        Assert.Equal(Ground, Floor(slab), 4);
        Assert.Contains(yard.All, body => body.Name == "loose");
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, Ground + 25, 12));
    }

    // --- Bodies that are somebody else's business ---

    [Fact]
    public void ABodyThatIsTakenFallsAndOneThatIsReleasedIsLeftAlone()
    {
        using var yard = new Yard();

        // A flyer, as far as this goes: a body in the air that nobody lets fall
        VoxelBody ship = Slab(30, Ground + 44, 12, 6, 3, 3);
        yard.AddBody(ship);

        // The top of the tower is cut off; the ship above it is no piece and stays
        Cut(yard, ThroughTheTower());
        yard.Settle();
        Assert.Equal(Ground + 44f, Floor(ship), 4);
        Assert.False(yard.Falling.Has(ship));

        // Taken, it comes down onto the roof of the top that fell before it
        float roof = Ground + 30f - yard.Landings.Single().Fell;
        yard.Falling.Take(ship);
        yard.Settle();
        Assert.True(yard.Falling.Has(ship));
        Assert.Equal(roof, Floor(ship), 1);

        // Released, it is nobody's again: lifted back up, it hangs there whatever is cut next
        yard.Falling.Release(ship);
        Assert.False(yard.Falling.Has(ship));

        ship.Position += Vector3.UnitY * 20f;
        Cut(yard, ThroughTheTower(height: 6f));
        yard.Settle();
        Assert.Equal(roof + 20f, Floor(ship), 1);
    }

    // --- The edges of the world ---

    [Fact]
    public void APieceWaitsWhereTheGroundIsNotLoaded()
    {
        using var yard = new Yard(loaded: false);

        VoxelBody slab = Slab(76, Ground + 18, 42, 4, 2, 4);

        // Nothing is known of what lies under it: it is not even let go
        Photograph.Placement placement = Put(yard, Ground + 19f, slab);
        yard.Settle();
        Assert.Equal(Ground + 18f, Floor(slab), 4);
        Assert.Empty(yard.Loosened);

        // Put down again with the ground there, it goes
        yard.Falling.Undo(placement);
        placement.TakeBack();
        yard.Falling.TakenBack(placement);

        yard.World.EnsureAround(new Vector3(40f, Ground, 40f), 5);
        Put(yard, Ground + 19f, slab);
        yard.Settle();
        Assert.Equal(Ground, Floor(slab), 4);
    }

    [Fact]
    public void APieceOverAHoleThroughTheWorldFallsOutOfIt()
    {
        using var yard = new Yard();

        // A shaft down to the last row, wider than the piece
        for (int y = 0; y < Ground; y++)
        for (int z = 40; z < 50; z++)
        for (int x = 74; x < 84; x++)
            yard.World.SetBlock(x, y, z, BlockRegistry.Air);

        VoxelBody slab = Slab(76, Ground + 18, 42, 4, 2, 4);
        Put(yard, Ground + 19f, slab);
        yard.Settle(atMost: 30f);

        Assert.Empty(yard.All);
        Assert.Equal(0, yard.Falling.Count);
        Assert.Empty(yard.Landings);
    }

    // --- What is too small to be seen falling ---

    /// <summary>
    /// A post well away from the tower with thirty blocks on top of it, cut through under them
    /// by a thin level frame: the top and the block of the post the cut leaves under it come
    /// loose, thirty-one blocks in all
    /// </summary>
    private static Photograph.Hole CutAPostUnderItsTop(Yard yard)
    {
        for (int y = Ground; y < Ground + 4; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);

        for (int top = 0; top < 30; top++)
            yard.World.SetBlock(48 + top % 2, Ground + 4 + top / 4, 60 + top / 2 % 2, BlockRegistry.Stone);

        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 2.3f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        return Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.6f, 0.012f, Near, 100f), preciseReach: 5f);
    }

    [Fact]
    public void TheFurtherOffTheMoreAPartNeedsToFall()
    {
        Assert.Equal(Falling.FewestToFall, Falling.FewestAt(0f));
        Assert.Equal(Falling.FewestToFall, Falling.FewestAt(2f * Falling.SeenFallingWithin));
        Assert.Equal(27, Falling.FewestAt(3f * Falling.SeenFallingWithin));
        Assert.Equal(1000, Falling.FewestAt(10f * Falling.SeenFallingWithin));
        Assert.True(Falling.FewestAt(float.MaxValue) > 1_000_000);
    }

    [Theory]
    [InlineData(0f, true, false)]
    [InlineData(120f, true, false)]
    [InlineData(135f, false, true)]
    [InlineData(400f, false, false)]
    public void WhatIsTooSmallToBeSeenFallingFromWhereTheEyeIsCrumbles(float metresOff, bool falls, bool crumbs)
    {
        using var yard = new Yard();
        Photograph.Hole hole = CutAPostUnderItsTop(yard);

        // Thirty-one blocks are seen falling from up to a hundred and twenty-five metres, measured
        // from the nearest of them: from this side the middle of the cube they lie in is twelve further
        yard.Falling.Eye = new Vector3(48.5f, Ground + 6.5f, 61.5f + metresOff);
        yard.Falling.CutOut(hole);
        yard.Settle();

        // Either way the top is gone from where it hung
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 4, 60));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(49, Ground + 10, 61));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground + 1, 60));

        if (falls)
        {
            Assert.Equal(31, Assert.Single(yard.All).CountSolid());
            Assert.Single(yard.Landings);
            Assert.Empty(yard.Crumbs);
        }
        else
        {
            // No body: and crumbs only where they would be seen
            Assert.Empty(yard.All);
            Assert.Empty(yard.Landings);
            Assert.Equal(crumbs, yard.Crumbs.Count > 0);
        }

        // Put back, the top is in the world again from however far it was seen
        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Empty(yard.All);
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground + 4, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(49, Ground + 10, 61));
    }

    [Theory]
    [InlineData(300f, true)]
    [InlineData(700f, false)]
    public void TheTopOfATowerFallsFromFarOffAndOnlyFromVeryFarItDoesNot(float metresOff, bool falls)
    {
        using var yard = new Yard();

        // Some eight hundred blocks above the cut: worth a body from four hundred metres, not from seven hundred
        yard.Falling.Eye = new Vector3(32f, Ground + 24f, 14f + metresOff);
        Cut(yard, ThroughTheTower());
        yard.Settle();

        Assert.Equal(falls ? 1 : 0, yard.All.Count);
        Assert.Equal(falls ? 1 : 0, yard.Landings.Count);
        Assert.Empty(yard.Crumbs);

        for (int y = Ground + 18; y < Ground + 30; y++)
            Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(30, y, 12));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void WhatACutLeavesOfAPieceGoesWithTheBitsWhenItIsOnlyAFewVoxels(int wide, bool stays)
    {
        using var yard = new Yard();

        // A flat piece on the ground, four rows deep, put there long ago
        VoxelBody flat = Slab(76, Ground, 42, wide, 1, 4);
        yard.AddBody(flat);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { flat }, Array.Empty<VoxelBody>()), new[] { flat });
        yard.Settle();

        // A narrow frame along it takes its two middle rows and leaves a row on either side:
        // they lie on the ground as before, twice three voxels or twice four
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, Ground + 0.5f, 44f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Cut(yard, FrustumVolume.FromPose(pose, 0.07f, 0.03f, Near, 40f));
        Assert.Same(flat, Assert.Single(hole.Cut));
        Assert.False(flat.IsSolidAt(new Vector3(77.5f, Ground + 0.5f, 43.5f)));
        Assert.False(flat.IsSolidAt(new Vector3(77.5f, Ground + 0.5f, 44.5f)));
        Assert.True(flat.IsSolidAt(new Vector3(77.5f, Ground + 0.5f, 42.3f)));
        Assert.True(flat.IsSolidAt(new Vector3(77.5f, Ground + 0.5f, 45.7f)));

        yard.Settle();

        Assert.Empty(yard.Landings);
        Assert.Equal(stays, yard.All.Contains(flat));
        Assert.Equal(stays, yard.Falling.Has(flat));
        Assert.Equal(stays, yard.Crumbs.Count == 0);

        // Put back, the piece is whole and where it lay, and stays there
        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Same(flat, Assert.Single(yard.All));
        Assert.True(yard.Falling.Has(flat));
        Assert.Equal(4 * wide, flat.CountSolid());
        Assert.Equal(Ground, Floor(flat), 4);
    }

    [Theory]
    [InlineData(0f, true)]
    [InlineData(300f, false)]
    public void APartOfAPieceIsMeasuredFromTheEyeLikeBlocksOfTheWorld(float metresOff, bool falls)
    {
        using var yard = new Yard();

        // A pillar on the ground with twelve voxels hanging in the air beside it, in one grid
        VoxelBody both = Slab(76, Ground, 42, 3, 9, 3);
        Fill(both, 8, 12, 0, 3, 1, 4);

        yard.Falling.Eye = new Vector3(85.5f + metresOff, Ground + 12.5f, 44f);
        Put(yard, Ground + 7.5f, both);
        yard.Settle();

        // Gone from the pillar's grid either way: as a piece of its own, or as nothing
        Assert.Equal(3 * 9 * 3, both.CountSolid());
        Assert.Equal(falls ? 2 : 1, yard.All.Count);
        Assert.Equal(falls ? 1 : 0, yard.Landings.Count);
    }

    [Fact]
    public void APieceTheCameraTookWholeIsLetGoOfOnceAndIsBackWhenItIsPutBack()
    {
        using var yard = new Yard();

        VoxelBody flat = Lying(yard, Slab(76, Ground, 42, 3, 1, 2));
        yard.Settle();

        // A frame takes all of it, with room to spare on every side
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, Ground + 0.5f, 43f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Cut(yard, FrustumVolume.FromPose(pose, 0.1f, 0.05f, Near, 40f));
        Assert.True(flat.IsEmpty);

        yard.Settle();

        Assert.Empty(yard.All);
        Assert.Empty(yard.Crumbs);
        Assert.Single(yard.LetGoOf, body => body == flat);

        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Same(flat, Assert.Single(yard.All));
        Assert.Equal(6, flat.CountSolid());
    }

    [Fact]
    public void WhatACutLeftOfAPieceIsNotForgottenWhenTheCameraActsAgainAtOnce()
    {
        using var yard = new Yard();

        VoxelBody flat = Slab(76, Ground, 42, 3, 1, 4);
        yard.AddBody(flat);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { flat }, Array.Empty<VoxelBody>()), new[] { flat });
        yard.Settle();

        // The cut that leaves two rows of it, and before anything is looked at, another through the tower
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, Ground + 0.5f, 44f), Vector3.UnitX, Vector3.UnitY);
        Cut(yard, FrustumVolume.FromPose(pose, 0.07f, 0.03f, Near, 40f));
        Cut(yard, ThroughTheTower());
        yard.Settle();

        // The tower's top came down, and the two rows went all the same
        Assert.Equal("loose", Assert.Single(yard.All).Name);
        Assert.False(yard.Falling.Has(flat));
    }

    [Fact]
    public void APrintThatIsPutDownLeavesNoMoreOfAPieceThanACutDoes()
    {
        using var yard = new Yard();

        VoxelBody flat = Slab(76, Ground, 42, 3, 1, 4);
        yard.AddBody(flat);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { flat }, Array.Empty<VoxelBody>()), new[] { flat });
        yard.Settle();

        // A print of nothing, put down along the piece through the same narrow frame
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, Ground + 0.5f, 44f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Placement placement = Photograph.Placement.Put(yard, Array.Empty<VoxelBody>(), pose, pose, 0.07f, Near, 40f, Reach);
        yard.Falling.Placed(placement, Array.Empty<VoxelBody>());
        yard.Settle();

        Assert.Empty(yard.All);
        Assert.False(yard.Falling.Has(flat));

        // Taken back, the piece is whole
        yard.Falling.Undo(placement);
        placement.TakeBack();
        yard.Falling.TakenBack(placement);
        yard.Settle();

        Assert.Same(flat, Assert.Single(yard.All));
        Assert.Equal(12, flat.CountSolid());
    }

    [Fact]
    public void ASmallPieceThatWasCutIsItselfAgainWhenTheCutIsPutBack()
    {
        using var yard = new Yard();

        // Four voxels on the ground: fewer than fall, but a piece all the same, as a print of four voxels is
        VoxelBody small = Slab(76, Ground, 42, 1, 1, 4);
        yard.AddBody(small);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { small }, Array.Empty<VoxelBody>()), new[] { small });
        yard.Settle();
        Assert.Same(small, Assert.Single(yard.All));

        // A cut takes its middle, and what is left goes
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, Ground + 0.5f, 44f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Cut(yard, FrustumVolume.FromPose(pose, 0.07f, 0.03f, Near, 40f));
        yard.Settle();
        Assert.Empty(yard.All);

        // Put back, it is the piece it was, and being small is no reason for it to go
        yard.Falling.Undo(hole);
        hole.Fill();
        yard.Falling.FilledIn(hole);
        yard.Settle();

        Assert.Same(small, Assert.Single(yard.All));
        Assert.True(yard.Falling.Has(small));
        Assert.Equal(4, small.CountSolid());
    }

    // --- Looking ahead ---

    [Fact]
    public void APieceLandsOnOneThatCameToRestUnderItWhileItFell()
    {
        using var yard = new Yard();

        // Both come loose together, the small one half a metre over the large one. The large
        // one is down after a metre, in the stretch the small one has already seen to be free.
        VoxelBody lower = Slab(76, Ground + 1, 42, 6, 2, 6);
        VoxelBody upper = Slab(78, Ground + 4, 44, 2, 2, 2);
        upper.Position -= Vector3.UnitY * 0.5f;
        Put(yard, Ground + 30f, lower, upper);

        yard.Settle();

        Assert.Equal(Ground, Floor(lower), 4);
        Assert.Equal(Ground + 2f, Floor(upper), 4);
        Assert.Equal(2, yard.Landings.Count);
    }

    /// <summary>
    /// Lets go of a piece that hangs not two metres over what is below it, and waits until it
    /// is on its way: it looked down once, saw what it will come down on, and has no reason
    /// of its own to look again before it is there
    /// </summary>
    private static void LetGoJustOver(Yard yard, VoxelBody piece)
    {
        piece.Position -= Vector3.UnitY * 0.1f;
        Put(yard, Ground + 70f, piece);

        for (int frame = 0; frame < 600 && !yard.Falling.IsFalling(piece); frame++) yard.Run(1);
        yard.Run(1);

        Assert.True(yard.Falling.IsFalling(piece));
    }

    /// <summary>A piece that lies on the ground, put there long ago</summary>
    private static VoxelBody Lying(Yard yard, VoxelBody piece)
    {
        yard.AddBody(piece);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { piece }, Array.Empty<VoxelBody>()), new[] { piece });
        return piece;
    }

    [Fact]
    public void APieceLetGoOfJustOverAnotherLandsOnIt()
    {
        using var yard = new Yard();

        // Three rows on the ground that are the top three of their grid: nothing of the grid is over them
        var lower = new VoxelBody("slab", 32, 1f) { Position = new Vector3(76f, Ground - 29f, 42f) + new Vector3(16f) };
        Fill(lower, 0, 29, 0, 6, 3, 6);
        Lying(yard, lower);
        yard.Settle();
        Assert.Empty(yard.Loosened);

        VoxelBody upper = Slab(78, Ground + 5, 44, 2, 2, 2);
        LetGoJustOver(yard, upper);
        yard.Settle();

        Assert.Equal(Ground + 3f, Floor(upper), 4);
        Assert.Equal(1.9f, Assert.Single(yard.Landings).Fell, 2);
    }

    [Fact]
    public void APieceFallsOnWhenWhatItWasAboutToLandOnIsTakenAway()
    {
        using var yard = new Yard();

        VoxelBody lower = Lying(yard, Slab(76, Ground, 42, 6, 3, 6));
        yard.Settle();

        VoxelBody upper = Slab(78, Ground + 5, 44, 2, 2, 2);
        LetGoJustOver(yard, upper);

        yard.Falling.Release(lower);
        yard.RemoveBody(lower);
        yard.Settle();

        Assert.Equal(Ground, Floor(upper), 4);
    }

    [Fact]
    public void APieceFallsOnWhenTheGroundItWasAboutToLandOnIsTakenAway()
    {
        using var yard = new Yard();

        VoxelBody slab = Slab(30, Ground + 32, 12, 4, 2, 4);
        LetGoJustOver(yard, slab);

        // The tower loses its five top rows under it
        for (int y = Ground + 25; y < Ground + 30; y++)
        for (int z = 10; z < 18; z++)
        for (int x = 28; x < 36; x++)
            yard.World.SetBlock(x, y, z, BlockRegistry.Air);

        yard.Settle();

        Assert.Equal(Ground + 25f, Floor(slab), 4);
    }

    [Fact]
    public void APieceComesDownOnABlockThatIsPutUnderItWhileItFalls()
    {
        using var yard = new Yard();

        VoxelBody slab = Slab(76, Ground + 2, 42, 4, 2, 4);
        LetGoJustOver(yard, slab);

        yard.World.SetBlock(77, Ground, 43, BlockRegistry.Stone);
        yard.Settle();

        Assert.Equal(Ground + 1f, Floor(slab), 4);
    }

    [Fact]
    public void APieceComesDownOnAPieceThatIsPutUnderItWhileItFalls()
    {
        using var yard = new Yard();

        // A hundred metres off, a post with a heavy top
        for (int y = Ground; y < Ground + 3; y++) yard.World.SetBlock(150, y, 60, BlockRegistry.Stone);
        for (int top = 0; top < 40; top++) yard.World.SetBlock(150 + top % 2, Ground + 3 + top / 4, 60 + top / 2 % 2, BlockRegistry.Stone);

        VoxelBody slab = Slab(76, Ground + 2, 42, 4, 2, 4);
        LetGoJustOver(yard, slab);

        // A piece is put under it, and with the same breath the far post is cut from under its
        // top. Until that top is meshed nothing is let go of, and that is longer than the slab
        // needs to come down: it has to see the piece below it without waiting for that.
        yard.MeshFrames = 25;
        CameraPose pose = CameraPose.FromLook(new Vector3(100f, Ground + 1.8f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        yard.Falling.CutOut(Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.1f, 0.02f, Near, 60f), preciseReach: 10f));

        VoxelBody flat = Lying(yard, Slab(76, Ground, 42, 4, 1, 4));
        yard.Settle();

        Assert.Equal(Ground, Floor(flat), 4);
        Assert.Equal(Ground + 1f, Floor(slab), 4);
        Assert.Contains(yard.All, body => body.Name == "loose");
    }

    [Fact]
    public void ALongFrameDoesNotCarryAPieceThroughWhatItLandsOn()
    {
        using var yard = new Yard();

        VoxelBody lower = Slab(76, Ground, 42, 6, 3, 6);
        yard.AddBody(lower);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { lower }, Array.Empty<VoxelBody>()), new[] { lower });
        yard.Settle();

        VoxelBody upper = Slab(78, Ground + 40, 44, 2, 2, 2);
        Put(yard, Ground + 41f, upper);

        // Half a second to a frame: metres at a time, and the last of them more than the piece is high
        for (int frame = 0; frame < 400 && yard.Falling.Busy; frame++) yard.Falling.Update(0.5f, Gravity);

        Assert.False(yard.Falling.Busy);
        Assert.Equal(Ground + 3f, Floor(upper), 4);
    }

    [Fact]
    public void APieceComesDownOnTheSlopeOfOneThatLiesTilted()
    {
        using var yard = new Yard();

        // A thick slab, tipped up at one end and sunk into the ground at the other, which holds
        // it: the middle of its top is a metre over the ground
        VoxelBody slope = Slab(70, Ground - 2, 38, 12, 4, 12);
        slope.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f);
        slope.Position += new Vector3(80f, Ground + 1f, 44f) - slope.ToWorld(new Vector3(6f, 4f, 6f));
        yard.AddBody(slope);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { slope }, Array.Empty<VoxelBody>()), new[] { slope });
        yard.Settle();
        Assert.Empty(yard.Loosened);

        // Over its upper half, and turned and tipped itself, so that it is not set down to the lattice once it lies
        VoxelBody block = Slab(84, Ground + 30, 42, 3, 3, 3);
        block.Orientation = Quaternion.CreateFromYawPitchRoll(0.5f, 0.2f, 0f);
        block.Position += new Vector3(82f, Ground + 30f, 44f) - block.ToWorld(new Vector3(1.5f));
        Put(yard, Ground + 45f, block);
        yard.Settle();

        Assert.Same(block, Assert.Single(yard.Landings).Body);

        // It lies on the slope: a finger's breadth under its underside is the slope, and nowhere is it in it
        List<Vector3> under = block.Underside(-Vector3.UnitY, fine: true);
        Assert.Contains(under, point => slope.IsSolidAt(block.ToWorld(point) - Vector3.UnitY * 0.03f));
        Assert.DoesNotContain(under, point => slope.IsSolidAt(block.ToWorld(point) - Vector3.UnitY * 0.01f));
        Assert.True(Floor(block) > Ground + 0.5f, "it went through the slope to the ground");
    }

    [Fact]
    public void APieceGoesOnDownWhenWhatItWasAboutToLandOnComesLooseItself()
    {
        using var yard = new Yard();

        // A post with a piece lying on it; and seventy metres on, in ground of its own, a second post with a heavy top
        for (int y = Ground; y < Ground + 3; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);
        for (int y = Ground; y < Ground + 3; y++) yard.World.SetBlock(120, y, 60, BlockRegistry.Stone);
        for (int top = 0; top < 40; top++) yard.World.SetBlock(120 + top % 2, Ground + 3 + top / 4, 60 + top / 2 % 2, BlockRegistry.Stone);

        VoxelBody onThePost = Lying(yard, Slab(47, Ground + 3, 59, 3, 2, 3));
        yard.Settle();
        Assert.Equal(Ground + 3f, Floor(onThePost), 4);

        VoxelBody upper = Slab(47, Ground + 7, 59, 3, 2, 3);
        LetGoJustOver(yard, upper);

        // A frame as thin as the posts takes the two upper blocks of the near one, and the far
        // one from under its top: so few blocks that looking at them is done in one go, however
        // busy the machine is. What comes loose there has to be meshed first: for a few frames
        // the piece on the near post still lies there, with the other on its way to it.
        yard.MeshFrames = 3;
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 1.8f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.012f, 0.02f, Near, 130f), preciseReach: 10f);
        Assert.Empty(hole.Cut);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 2, 60));
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(120, Ground + 3, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(120, Ground + 5, 60));

        yard.Falling.CutOut(hole);

        yard.Run(2);
        Assert.False(yard.Falling.IsFalling(onThePost));
        Assert.True(yard.Falling.IsFalling(upper));

        yard.Settle();

        // Both are down: the one on what is left of the post, and the other on it, not where it lay before
        Assert.Equal(Ground + 1f, Floor(onThePost), 4);
        Assert.Equal(Ground + 3f, Floor(upper), 4);
        Assert.Contains(yard.All, body => body.Name == "loose");
    }

    [Fact]
    public void WhatComesBackWhenACutIsUndoneIsThereForWhatIsStillFalling()
    {
        using var yard = new Yard();

        VoxelBody flat = Slab(76, Ground, 42, 3, 1, 4);
        yard.AddBody(flat);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { flat }, Array.Empty<VoxelBody>()), new[] { flat });
        yard.Settle();

        // A slab comes down over it from far above
        VoxelBody slab = Slab(76, Ground + 45, 42, 4, 2, 4);
        Put(yard, Ground + 46f, slab);
        yard.Run(30);
        Assert.True(yard.Falling.IsFalling(slab));

        // Meanwhile a cut leaves so little of the flat piece that it goes
        CameraPose pose = CameraPose.FromLook(new Vector3(60f, Ground + 0.5f, 44f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Cut(yard, FrustumVolume.FromPose(pose, 0.07f, 0.03f, Near, 40f));

        for (int frame = 0; frame < 2000 && Floor(slab) > Ground + 4f; frame++) yard.Run(1);
        Assert.DoesNotContain(flat, yard.All);
        Assert.InRange(Floor(slab), Ground + 3f, Ground + 4f);

        // Four metres over the ground, which is all it has below it, what the cut left is back
        yard.Falling.Undo(hole);
        Assert.Contains(flat, yard.All);

        for (int frame = 0; frame < 600 && yard.Falling.IsFalling(slab); frame++) yard.Run(1);

        // It lies on the two rows the cut left of the piece
        Assert.Equal(Ground + 1f, Floor(slab), 4);
    }

    [Fact]
    public void APieceThatFellIsWhereItCameDownForWhatFallsOnItLater()
    {
        using var yard = new Yard();

        // A piece on a post ten blocks high, and somewhere else a piece that falls while it lies there
        for (int y = Ground; y < Ground + 10; y++) yard.World.SetBlock(48, y, 60, BlockRegistry.Stone);

        VoxelBody onThePost = Slab(47, Ground + 10, 59, 3, 2, 3);
        yard.AddBody(onThePost);
        yard.Falling.Placed(new Photograph.Placement(Quaternion.Identity, new[] { onThePost }, Array.Empty<VoxelBody>()), new[] { onThePost });

        Put(yard, Ground + 19f, Slab(76, Ground + 18, 42, 4, 2, 4));
        yard.Settle();
        Assert.Equal(Ground + 10f, Floor(onThePost), 4);

        // A frame takes all of the post but its lowest block: the piece comes down nine metres
        CameraPose pose = CameraPose.FromLook(new Vector3(8f, Ground + 5.5f, 60.5f), Vector3.UnitX, Vector3.UnitY);
        Photograph.Hole hole = Photograph.Hole.Carve(yard, FrustumVolume.FromPose(pose, 0.3f, 0.111f, Near, 60f), preciseReach: 10f);
        Assert.Empty(hole.Cut);
        Assert.Equal(BlockRegistry.Air, yard.World.GetBlock(48, Ground + 9, 60));
        Assert.Equal(BlockRegistry.Stone, yard.World.GetBlock(48, Ground, 60));

        yard.Falling.CutOut(hole);
        yard.Settle();
        Assert.Equal(Ground + 1f, Floor(onThePost), 4);

        // What is let go of over it now lands on it there, not where it lay before and not on the ground
        VoxelBody later = Slab(47, Ground + 30, 59, 3, 2, 3);
        Put(yard, Ground + 31f, later);
        yard.Settle();

        Assert.Equal(Ground + 3f, Floor(later), 4);
    }
}
