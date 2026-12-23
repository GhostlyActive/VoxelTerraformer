using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.MathTools;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// What flies over the city. Every flyer is a voxel body the game moves along a path each
/// frame; nothing stops one from flying through a tower except where its path was laid.
/// </summary>
public class SkyTests
{
    private const float Frame = 1f / 30f;

    private sealed class Air : IBodyHost
    {
        public List<VoxelBody> All { get; } = new();

        public VoxelWorld World => throw new InvalidOperationException("Nothing here needs a world");
        public IReadOnlyList<VoxelBody> Bodies => All;
        public void AddBody(VoxelBody body) => All.Add(body);
        public void RemoveBody(VoxelBody body) => All.Remove(body);
        public void WithdrawBody(VoxelBody body) => All.Remove(body);
    }

    private static readonly BuiltCity City = new();
    private static readonly Vector3 PierHead = City.Generator.Landmark<Pier>().Hub;

    private static Sky Build(out Air air)
    {
        air = new Air();
        return new Sky(air, City.Materials, PierHead, new Random(3));
    }

    private static VoxelBody Named(Air air, string name, int which = 0) => air.All.Where(body => body.Name == name).ElementAt(which);

    /// <summary>The highest roof under a body and for a way around it</summary>
    private static int RoofUnder(Vector3 at, int around)
    {
        int highest = 0;
        for (int dz = -around; dz <= around; dz += 4)
        for (int dx = -around; dx <= around; dx += 4)
            highest = Math.Max(highest, City.Top((int)MathF.Floor(at.X) + dx, (int)MathF.Floor(at.Z) + dz));

        return highest;
    }

    [Fact]
    public void AnAirshipTwoHelicoptersGullsAndAnAirlinerAreUp()
    {
        Build(out Air air);

        Assert.Single(air.All, body => body.Name == "airship");
        Assert.Single(air.All, body => body.Name == "airliner");
        Assert.Equal(2, air.All.Count(body => body.Name == "helicopter"));
        Assert.Equal(2, air.All.Count(body => body.Name == "rotor"));
        Assert.Equal(Sky.Gulls, air.All.Count(body => body.Name == "gull"));

        Assert.All(air.All, body => Assert.False(body.IsEmpty, $"the {body.Name} is made of nothing"));
    }

    [Fact]
    public void TheAirshipGoesRoundDowntownAndClearsEveryRoof()
    {
        Sky sky = Build(out Air air);
        VoxelBody airship = Named(air, "airship");
        Vector3 start = airship.Position;
        float furthest = 0f;

        // One round takes a little over three minutes
        for (int second = 0; second < 200; second += 2)
        {
            sky.Update(2f);
            furthest = MathF.Max(furthest, Vector3.Distance(start, airship.Position));

            Assert.True(RoofUnder(airship.Position, 32) < airship.Position.Y - 10f, $"the airship meets a roof at {airship.Position}");
            Assert.InRange(new Vector2(airship.Position.X, airship.Position.Z).Length(), 200f, 340f);
        }

        Assert.True(furthest > 400f, $"the airship got {furthest:0} m from where it started");
    }

    [Fact]
    public void TheHelicoptersClearTheRoofsAndTheBeach()
    {
        Sky sky = Build(out Air air);
        VoxelBody overTown = Named(air, "helicopter", 0);
        VoxelBody alongTheBeach = Named(air, "helicopter", 1);

        for (int second = 0; second < 240; second++)
        {
            sky.Update(1f);

            Assert.True(RoofUnder(overTown.Position, 12) < overTown.Position.Y - 6f, $"the helicopter meets a roof at {overTown.Position}");
            Assert.True(RoofUnder(alongTheBeach.Position, 8) < alongTheBeach.Position.Y - 6f, $"the helicopter meets something at {alongTheBeach.Position}");
        }
    }

    [Fact]
    public void EveryFlyerPointsTheWayItFlies()
    {
        Sky sky = Build(out Air air);
        sky.Update(5f);

        Dictionary<VoxelBody, Vector3> before = sky.Bodies.ToDictionary(body => body, body => body.Position);
        sky.Update(Frame);

        foreach (VoxelBody body in sky.Bodies)
        {
            Vector3 moved = body.Position - before[body];
            Assert.True(moved.Length() > 0.05f, $"the {body.Name} stands still");

            // A body's forward is its own +X; a gull rolls about it, which leaves it where it points
            Vector3 nose = body.DirectionToWorld(Vector3.UnitX);
            Assert.True(Vector3.Dot(Vector3.Normalize(moved with { Y = 0f }), nose) > 0.98f, $"the {body.Name} flies {moved} with its nose at {nose}");
        }
    }

    [Fact]
    public void ARotorStaysOverItsHelicopterAndTurns()
    {
        Sky sky = Build(out Air air);

        for (int i = 0; i < 2; i++)
        {
            VoxelBody helicopter = Named(air, "helicopter", i);
            VoxelBody rotor = Named(air, "rotor", i);
            float spin = rotor.Spin;

            for (int frame = 0; frame < 90; frame++)
            {
                sky.Update(Frame);

                Vector3 over = rotor.Position - helicopter.Position;
                Assert.InRange(over.Y, 2f, 3f);
                Assert.True(new Vector2(over.X, over.Z).Length() < 1.5f);

                // On the mast, which is a little ahead of the middle of the cabin
                Assert.True(Vector3.Dot(over, helicopter.DirectionToWorld(Vector3.UnitX)) > 1f);
                Assert.NotEqual(spin, rotor.Spin);
                spin = rotor.Spin;
            }

            // The blades lie flat whichever way the helicopter is heading
            Assert.Equal(1f, rotor.DirectionToWorld(Vector3.UnitY).Y, 3);
        }
    }

    [Fact]
    public void TheGullsStayAboutTheEndOfThePier()
    {
        Sky sky = Build(out Air air);
        List<VoxelBody> gulls = air.All.Where(body => body.Name == "gull").ToList();
        var rolled = new HashSet<VoxelBody>();

        for (int frame = 0; frame < 60 * 30; frame++)
        {
            sky.Update(Frame);

            foreach (VoxelBody gull in gulls)
            {
                var fromThePier = new Vector2(gull.Position.X - PierHead.X, gull.Position.Z - PierHead.Z);
                Assert.True(fromThePier.Length() < 80f, $"a gull is {fromThePier.Length():0} m from the pier");
                Assert.True(gull.Position.Y > Pier.DeckRow + 8, $"a gull is down at row {gull.Position.Y:0}");

                if (MathF.Abs(gull.DirectionToWorld(Vector3.UnitY).Y) < 0.995f) rolled.Add(gull);
            }
        }

        // They are not all in one place, and each rocks from wing to wing as it glides
        Assert.True(gulls.Select(gull => gull.Position).Distinct().Count() == Sky.Gulls);
        Assert.Equal(Sky.Gulls, rolled.Count);
    }

    [Fact]
    public void TheAirlinerClimbsOutOverTheSeaAndComesByAgain()
    {
        Sky sky = Build(out Air air);
        VoxelBody airliner = Named(air, "airliner");

        float lowest = float.MaxValue;
        float highest = 0f;
        int passes = 0;
        bool seen = true;

        for (int second = 0; second < 600; second++)
        {
            sky.Update(1f);

            bool here = airliner.Position.Y > 0f;
            if (here && !seen) passes++;
            seen = here;
            if (!here) continue;

            lowest = MathF.Min(lowest, airliner.Position.Y);
            highest = MathF.Max(highest, airliner.Position.Y);

            // Over the water and the beach, well clear of the towers
            Assert.True(airliner.Position.Z > 800f);
            Assert.True(RoofUnder(airliner.Position, 28) < airliner.Position.Y - 20f);
        }

        Assert.InRange(passes, 3, 5);
        Assert.True(highest - lowest > 150f, $"it climbs from {lowest:0} to {highest:0}");
    }

    /// <summary>A photograph can take a flyer whole or in part: the path it is on must not mind what is left of it</summary>
    [Fact]
    public void WhatIsLeftOfAFlyerFliesOn()
    {
        Sky sky = Build(out Air air);
        VoxelBody airship = sky.Airship;
        Vector3 before = airship.Position;

        // Out of the scene, as a body is that nothing was left of, and back in, as taking the photograph back does
        air.RemoveBody(airship);
        sky.Update(10f);
        air.AddBody(airship);

        Assert.True(Vector3.Distance(before, airship.Position) > 50f);
        Assert.Same(airship, Named(air, "airship"));
    }
}

/// <summary>
/// Flyers in photographs. What a print shows enough of flies on where the print is put down,
/// the way a car in a print drives on; what it shows too little of is a piece like any other.
/// The photographs are taken and put down the way the game does it, without its window, over
/// a flat piece of world in which walls can be stood in a flyer's way.
/// </summary>
public class PhotographedFlyerTests
{
    private const float Frame = 1f / 30f;
    private const float PreciseReach = 50f;
    private const float Near = 0.5f;
    private const int Ground = 20;

    private sealed class Flat : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < Ground; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockRegistry.Stone;
        }
    }

    private static readonly CityGenerator City = new();

    /// <summary>A level piece of world a few hundred metres across, and over it the sky with everything that flies in it</summary>
    private sealed class Field : IBodyHost, IDisposable
    {
        public VoxelWorld World { get; } = new(null, new Flat(), viewDistanceChunks: 6, worldHeight: 128);
        public List<VoxelBody> All { get; } = new();
        public Sky Sky { get; }

        /// <summary>What the sky said of the flyers in the print that was put down last</summary>
        public IReadOnlyList<(string Name, Flight Flight)> Said { get; set; } = Array.Empty<(string, Flight)>();

        public Field()
        {
            World.EnsureAround(new Vector3(0f, Ground, 0f), 6);
            Sky = new Sky(this, City.Materials, City.Landmark<Pier>().Hub, new Random(3));
        }

        public IReadOnlyList<VoxelBody> Bodies => All;
        public void AddBody(VoxelBody body) => All.Add(body);
        public void RemoveBody(VoxelBody body) => All.Remove(body);
        public void WithdrawBody(VoxelBody body) => All.Remove(body);
        public void Dispose() => World.Dispose();

        public VoxelBody Named(string name, int which = 0) => All.Where(body => body.Name == name).ElementAt(which);

        public void Run(float seconds, Action? eachFrame = null)
        {
            for (int frame = 0; frame < seconds / Frame; frame++)
            {
                Sky.Update(Frame);
                eachFrame?.Invoke();
            }
        }

        /// <summary>A wall across the way east, from the ground up, and if asked a roof from there back over the origin</summary>
        public void Wall(int x, int top, bool roofed = false)
        {
            for (int z = -90; z <= 90; z++)
            for (int y = Ground; y < top; y++)
            {
                World.SetBlock(x, y, z, BlockRegistry.Stone);
                World.SetBlock(x + 1, y, z, BlockRegistry.Stone);
            }

            if (!roofed) return;

            for (int z = -30; z <= 30; z++)
            for (int roofX = -30; roofX <= x; roofX++)
                World.SetBlock(roofX, top, z, BlockRegistry.Stone);
        }

        /// <summary>A pillar from the ground up, a few metres across</summary>
        public void Pillar(int x, int fromZ, int toZ, int top)
        {
            for (int z = fromZ; z <= toZ; z++)
            for (int y = Ground; y < top; y++)
            {
                World.SetBlock(x, y, z, BlockRegistry.Stone);
                World.SetBlock(x + 1, y, z, BlockRegistry.Stone);
            }
        }

        public bool SolidAt(Vector3 point) => BlockRegistry.IsSolid(World.GetBlock((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y), (int)MathF.Floor(point.Z)));
    }

    /// <summary>What a photograph holds: its pieces, for every body it copied the copy, and the frame it was taken with</summary>
    private sealed record Photo(List<VoxelBody> Pieces, Dictionary<VoxelBody, VoxelBody> Copies, CameraPose From, float TanHalf, float Depth);

    /// <summary>The frame of a photograph of a body from its side: its nose points to the right of the picture</summary>
    private static (CameraPose From, FrustumVolume Volume, float Depth) Frame_(VoxelBody target, float metres, float ahead, float tanHalf)
    {
        Vector3 nose = target.DirectionToWorld(Vector3.UnitX);
        Vector3 side = Vector3.Normalize(Vector3.Cross(nose, Vector3.UnitY));
        CameraPose from = CameraPose.FromLook(target.Position + nose * ahead + side * metres, -side, Vector3.UnitY);
        float depth = metres + 60f;

        return (from, FrustumVolume.FromPose(from, tanHalf, tanHalf, Near, depth), depth);
    }

    /// <summary>
    /// A photograph of a body from <paramref name="metres"/> to its side, aimed <paramref name="ahead"/>
    /// of its middle; with <paramref name="without"/>, as if that body had not been there
    /// </summary>
    private static Photo Take(Field field, VoxelBody target, float metres = 90f, float ahead = 0f, float tanHalf = 0.45f, VoxelBody? without = null)
    {
        (CameraPose from, FrustumVolume volume, float depth) = Frame_(target, metres, ahead, tanHalf);
        var pieces = new List<VoxelBody>();
        var copies = new Dictionary<VoxelBody, VoxelBody>();

        foreach (VoxelBody body in field.All.ToList())
        {
            if (body == without || body.CopyInside(volume, PreciseReach) is not { } copy) continue;

            pieces.Add(copy);
            copies[body] = copy;
            field.Sky.Photographed(body, copy);
        }

        return new Photo(pieces, copies, from, tanHalf, depth);
    }

    /// <summary>The pose to hold a print of <see cref="Take"/> in so that its subject comes to lie at a place, nose towards a heading</summary>
    private static CameraPose Holding(Vector3 at, Vector3 heading, float metres = 90f, float roll = 0f)
    {
        Vector3 look = Vector3.Cross(Vector3.UnitY, heading);
        return CameraPose.FromLook(at - look * metres, look, Vector3.UnitY, roll);
    }

    private static Photograph.Placement Place(Field field, Photo photo, CameraPose to)
    {
        Photograph.Placement placement = Photograph.Placement.Put(field, photo.Pieces, photo.From, to, photo.TanHalf, Near, photo.Depth, PreciseReach);
        field.Said = field.Sky.Placed(placement);
        return placement;
    }

    private static void TakeBack(Field field, Photograph.Placement placement)
    {
        placement.TakeBack();
        field.Sky.TakenBack(placement);
    }

    private static readonly Vector3 There = new(0f, 70f, 0f);

    [Fact]
    public void AnAirshipInAPhotographFliesOnFromWhereItIsPutDown()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;

        Photo photo = Take(field, airship);
        VoxelBody copy = photo.Copies[airship];
        Assert.Equal(airship.CountSolid(), copy.CountSolid());

        Place(field, photo, Holding(There, Vector3.UnitZ));

        Assert.Equal(new[] { ("airship", Flight.FliesOn) }, field.Said);
        Assert.Contains(copy, field.All);
        Assert.Contains(copy, field.Sky.Bodies);
        Assert.True(Vector3.Distance(copy.Position, There) < 0.5f, $"the copy was put at {copy.Position}");

        Vector3 original = airship.Position;
        field.Run(10f);

        // Nine metres a second, as its original makes, the way it was put, nose first, and level
        Vector3 flown = copy.Position - There;
        Assert.InRange(flown.Length(), 80f, 92f);
        Assert.True(Vector3.Dot(Vector3.Normalize(flown), Vector3.UnitZ) > 0.95f, $"it flew {flown}");
        Assert.True(Vector3.Dot(copy.DirectionToWorld(Vector3.UnitX), Vector3.Normalize(flown)) > 0.95f);
        Assert.Equal(There.Y, copy.Position.Y, 2);
        Assert.Equal(1f, copy.DirectionToWorld(Vector3.UnitY).Y, 3);

        // And its original goes on its round as if nothing had happened
        Assert.InRange(Vector3.Distance(airship.Position, original), 80f, 92f);
        Assert.True(Vector3.Distance(airship.Position, copy.Position) > 150f);
    }

    /// <summary>The round its original was on, turned the way the picture was turned and moved to where it was put: a step for a step</summary>
    [Fact]
    public void ItFliesThePathOfItsOriginalTurnedAsThePictureWas()
    {
        using var field = new Field();
        VoxelBody gull = field.Named("gull", 2);

        Photo photo = Take(field, gull, metres: 6f);
        VoxelBody copy = photo.Copies[gull];

        Vector3 was = gull.DirectionToWorld(Vector3.UnitX) with { Y = 0f };
        Vector3 from = gull.Position;
        var now = new Vector3(-1f, 0f, 0f);

        Place(field, photo, Holding(There, now, metres: 6f));
        Assert.Equal(new[] { ("gull", Flight.FliesOn) }, field.Said);

        Vector3 put = copy.Position;
        Quaternion turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(Vector3.Cross(Vector3.Normalize(was), now).Y, Vector3.Dot(Vector3.Normalize(was), now)));
        float furthest = 0f;

        field.Run(20f, () =>
        {
            Vector3 expected = put + Vector3.Transform(gull.Position - from, turned);
            Assert.True(Vector3.Distance(expected, copy.Position) < 0.3f, $"the copy is at {copy.Position}, its original's path puts it at {expected}");
            furthest = MathF.Max(furthest, Vector3.Distance(put, copy.Position));
        });

        Assert.True(furthest > 15f, $"the gull got {furthest:0.0} m from where it was put");
    }

    [Fact]
    public void PutDownAskewItComesLevel()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;

        Photo photo = Take(field, airship);
        VoxelBody copy = photo.Copies[airship];
        Place(field, photo, Holding(There, Vector3.UnitX, roll: 0.6f));

        Assert.Equal(new[] { ("airship", Flight.FliesOn) }, field.Said);
        Assert.True(copy.DirectionToWorld(Vector3.UnitX).Y is > 0.4f or < -0.4f, "the print was not put down askew");

        // It does not jump level, and it does get there
        field.Run(Frame);
        Assert.True(MathF.Abs(copy.DirectionToWorld(Vector3.UnitX).Y) > 0.35f);

        field.Run(Sky.RightingSeconds + 0.2f);
        Assert.Equal(0f, copy.DirectionToWorld(Vector3.UnitX).Y, 3);
        Assert.Equal(1f, copy.DirectionToWorld(Vector3.UnitY).Y, 3);

        // Level, on a level path from the height it was put at
        float height = copy.Position.Y;
        field.Run(5f);
        Assert.Equal(height, copy.Position.Y, 2);
        Assert.Equal(There.Y, height, 0);
    }

    [Fact]
    public void TooLittleOfAFlyerStaysWhereItIsPut()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;

        // A narrow picture of its nose
        Photo photo = Take(field, airship, ahead: 22f, tanHalf: 0.08f);
        VoxelBody nose = photo.Copies[airship];
        Assert.InRange(nose.CountSolid(), 1, (int)(airship.CountSolid() * Sky.Enough) - 1);

        Place(field, photo, Holding(There, Vector3.UnitZ));
        Assert.Equal(new[] { ("airship", Flight.TooLittle) }, field.Said);

        Vector3 put = nose.Position;
        Quaternion lies = nose.Orientation;
        field.Run(5f);

        Assert.Equal(put, nose.Position);
        Assert.Equal(lies, nose.Orientation);
        Assert.Contains(nose, field.All);
        Assert.DoesNotContain(nose, field.Sky.Bodies);
    }

    /// <summary>Three quarters of it is what it takes: a picture that just misses the tail fins still flies</summary>
    [Fact]
    public void MostOfAFlyerIsEnough()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;

        Photo photo = Take(field, airship, ahead: 12f, tanHalf: 0.36f);
        VoxelBody most = photo.Copies[airship];
        Assert.InRange(most.CountSolid(), (int)(airship.CountSolid() * Sky.Enough), airship.CountSolid() - 1);

        Place(field, photo, Holding(There, Vector3.UnitZ));
        Assert.Equal(new[] { ("airship", Flight.FliesOn) }, field.Said);

        Vector3 put = most.Position;
        field.Run(4f);
        Assert.True(Vector3.Distance(put, most.Position) > 30f);
    }

    [Fact]
    public void AHelicopterThatFliesNoMoreIsGroundedWithItsRotor()
    {
        using var field = new Field();
        VoxelBody helicopter = field.Named("helicopter");
        VoxelBody rotor = field.Named("rotor");

        Assert.Contains(helicopter, field.Sky.Aloft);
        Assert.Contains(rotor, field.Sky.Aloft);
        Assert.Empty(field.Sky.Grounded);

        // A cut takes most of its body; nothing touches the rotor
        int body = helicopter.CountSolid();
        int blades = rotor.CountSolid();
        Photograph.Hole hole = Photograph.Hole.Carve(field, Frame_(helicopter, 30f, 2f, 0.12f).Volume, PreciseReach, spared: rotor);
        field.Sky.CutOut(hole);

        Assert.InRange(helicopter.CountSolid(), 1, (int)(body * Sky.Enough) - 1);
        Assert.Equal(blades, rotor.CountSolid());

        // Both are grounded: a rotor does not stay up over a body that goes down
        Assert.Equal(new[] { helicopter, rotor }, field.Sky.Grounded);
        Assert.DoesNotContain(helicopter, field.Sky.Aloft);
        Assert.DoesNotContain(rotor, field.Sky.Aloft);

        // Filled in again, they fly
        hole.Fill();
        field.Sky.FilledIn(hole);
        Assert.Empty(field.Sky.Grounded);
        Assert.Contains(rotor, field.Sky.Aloft);
    }

    [Fact]
    public void AHelicopterFliesOnlyWithItsRotorInThePicture()
    {
        using var field = new Field();
        VoxelBody helicopter = field.Named("helicopter");
        VoxelBody rotor = field.Named("rotor");

        Photo alone = Take(field, helicopter, metres: 30f, without: rotor);
        Assert.Single(alone.Pieces);
        Place(field, alone, Holding(There, Vector3.UnitZ, metres: 30f));
        Assert.Equal(new[] { ("helicopter", Flight.TooLittle) }, field.Said);

        Vector3 put = alone.Copies[helicopter].Position;
        field.Run(3f);
        Assert.Equal(put, alone.Copies[helicopter].Position);

        // With its rotor it flies, and the rotor stays on its mast and turns
        Photo whole = Take(field, helicopter, metres: 30f);
        Assert.Equal(2, whole.Pieces.Count);
        VoxelBody body = whole.Copies[helicopter];
        VoxelBody blades = whole.Copies[rotor];

        var there = new Vector3(40f, 90f, -40f);
        Place(field, whole, Holding(there, Vector3.UnitX, metres: 30f));
        Assert.Equal(new[] { ("helicopter", Flight.FliesOn) }, field.Said);

        float spin = blades.Spin;
        field.Run(3f, () =>
        {
            Vector3 over = blades.Position - body.Position;
            Assert.InRange(over.Y, 2f, 3f);
            Assert.True(new Vector2(over.X, over.Z).Length() < 1.5f);
            Assert.NotEqual(spin, blades.Spin);
            spin = blades.Spin;
        });

        Assert.InRange(Vector3.Distance(there, body.Position), 60f, 80f);
    }

    [Fact]
    public void ARotorAloneDoesNotFly()
    {
        using var field = new Field();
        VoxelBody helicopter = field.Named("helicopter");
        VoxelBody rotor = field.Named("rotor");

        Photo photo = Take(field, helicopter, metres: 30f, without: helicopter);
        Assert.Single(photo.Pieces);

        Place(field, photo, Holding(There, Vector3.UnitZ, metres: 30f));
        Assert.Empty(field.Said);

        Vector3 put = photo.Copies[rotor].Position;
        float spin = photo.Copies[rotor].Spin;
        field.Run(2f);

        Assert.Equal(put, photo.Copies[rotor].Position);
        Assert.Equal(spin, photo.Copies[rotor].Spin);
    }

    [Fact]
    public void TakenBackItIsAPictureAgainAndPutDownAgainItFliesAgain()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;
        Vector3 shotAt = airship.Position;

        Photo photo = Take(field, airship);
        VoxelBody copy = photo.Copies[airship];

        Photograph.Placement placement = Place(field, photo, Holding(There, Vector3.UnitZ));
        field.Run(3f);
        Assert.True(Vector3.Distance(copy.Position, There) > 20f);

        TakeBack(field, placement);

        // Out of the world, and as it was when the picture was taken
        Assert.DoesNotContain(copy, field.All);
        Assert.DoesNotContain(copy, field.Sky.Bodies);
        Assert.True(Vector3.Distance(copy.Position, shotAt) < 0.01f);

        field.Run(2f);
        Assert.True(Vector3.Distance(copy.Position, shotAt) < 0.01f);

        // Put down somewhere else, it starts from there
        var elsewhere = new Vector3(-50f, 90f, 30f);
        Place(field, photo, Holding(elsewhere, Vector3.UnitX));
        Assert.Equal(new[] { ("airship", Flight.FliesOn) }, field.Said);
        Assert.True(Vector3.Distance(copy.Position, elsewhere) < 0.5f);

        field.Run(3f);
        Assert.InRange(Vector3.Distance(copy.Position, elsewhere), 22f, 30f);
        Assert.True(Vector3.Dot(Vector3.Normalize(copy.Position - elsewhere), Vector3.UnitX) > 0.95f);
        Assert.Single(field.Sky.Bodies, body => body == copy);
    }

    [Fact]
    public void ACopyOfACopyFliesOnToo()
    {
        using var field = new Field();
        VoxelBody gull = field.Named("gull", 4);

        Photo first = Take(field, gull, metres: 6f);
        VoxelBody copy = first.Copies[gull];
        Place(field, first, Holding(There, Vector3.UnitZ, metres: 6f));
        field.Run(2f);

        // A picture of the gull that came out of a picture, put down heading the other way
        Photo second = Take(field, copy, metres: 6f);
        VoxelBody again = second.Copies[copy];
        var elsewhere = new Vector3(30f, 60f, 30f);

        Vector3 heading = copy.DirectionToWorld(Vector3.UnitX) with { Y = 0f };
        Place(field, second, Holding(elsewhere, -Vector3.Normalize(heading), metres: 6f));
        Assert.Equal(new[] { ("gull", Flight.FliesOn) }, field.Said);

        // From there on the two fly the same round, one the mirror of the other through the place between them
        Vector3 copyAt = copy.Position;
        Vector3 againAt = again.Position;

        field.Run(6f, () =>
        {
            Vector3 one = copy.Position - copyAt;
            Vector3 other = again.Position - againAt;
            Assert.True(Vector3.Distance(new Vector3(-one.X, one.Y, -one.Z), other) < 0.3f, $"one flew {one}, the other {other}");
        });

        Assert.True(Vector3.Distance(again.Position, againAt) > 5f);
    }

    [Fact]
    public void ItClimbsOverWhatIsInItsWay()
    {
        using var field = new Field();
        field.Wall(x: 60, top: 70);

        VoxelBody helicopter = field.Named("helicopter");
        Photo photo = Take(field, helicopter, metres: 30f);
        VoxelBody body = photo.Copies[helicopter];

        var low = new Vector3(0f, 40f, 0f);
        Place(field, photo, Holding(low, Vector3.UnitX, metres: 30f));
        Assert.Equal(new[] { ("helicopter", Flight.FliesOn) }, field.Said);

        float highest = 0f;
        float lastX = body.Position.X;
        float waited = 0f;

        // Until it is well past the wall; its round would bring it back in the end
        while (body.Position.X < 80f && waited < 20f)
        {
            field.Run(Frame);
            waited += Frame;

            // Never in the wall, never backwards, never down
            Vector3 nose = body.DirectionToWorld(Vector3.UnitX);
            Assert.False(field.SolidAt(body.Position) || field.SolidAt(body.Position + nose * 4f) || field.SolidAt(body.Position - Vector3.UnitY * 2f), $"it flew into the wall at {body.Position}");
            Assert.True(body.Position.Y >= highest - 0.001f, $"it came down at {body.Position}");
            Assert.True(body.Position.X >= lastX - 0.001f, $"it went back at {body.Position}");

            // It rises well short of the wall, not with its nose against it
            if (body.Position.Y < 68f) Assert.True(body.Position.X < 50f, $"still low at {body.Position}");

            highest = body.Position.Y;
            lastX = body.Position.X;
        }

        // Over the top and on, later than it would have been with nothing in the way
        Assert.True(body.Position.X >= 80f, $"after {waited:0} s it has got to {body.Position}");
        Assert.True(highest > 72f, $"it climbed to {highest:0.0}");
        Assert.True(waited > 80f / 24f + 2f, $"it was past the wall after {waited:0.0} s");
    }

    /// <summary>With nothing in the way it stays at the height it was put at: the climbing is for obstacles only</summary>
    [Fact]
    public void WithNothingInItsWayItKeepsItsHeight()
    {
        using var field = new Field();

        VoxelBody helicopter = field.Named("helicopter");
        Photo photo = Take(field, helicopter, metres: 30f);
        VoxelBody body = photo.Copies[helicopter];

        var low = new Vector3(0f, 40f, 0f);
        Place(field, photo, Holding(low, Vector3.UnitX, metres: 30f));

        field.Run(6f, () => Assert.Equal(low.Y, body.Position.Y, 3));
        Assert.InRange(Vector3.Distance(low, body.Position), 130f, 150f);
    }

    [Fact]
    public void WithNoRoomToClimbItWaitsInFrontOfTheWall()
    {
        using var field = new Field();
        field.Wall(x: 60, top: 55, roofed: true);

        VoxelBody helicopter = field.Named("helicopter");
        Photo photo = Take(field, helicopter, metres: 30f);
        VoxelBody body = photo.Copies[helicopter];

        var low = new Vector3(0f, 40f, 0f);
        Place(field, photo, Holding(low, Vector3.UnitX, metres: 30f));

        field.Run(15f, () =>
        {
            Assert.False(field.SolidAt(body.Position + body.DirectionToWorld(Vector3.UnitX) * 4f), $"it flew into the wall at {body.Position}");
            Assert.False(field.SolidAt(body.Position + Vector3.UnitY * 3f), $"it rose into the roof at {body.Position}");
        });

        // It rose as far as there was room, and then came right up to the wall: there it hangs, under the roof, on this side
        Assert.InRange(body.Position.X, 48f, 56f);
        Assert.InRange(body.Position.Y, low.Y, 55f - 3f);

        Vector3 hangs = body.Position;
        field.Run(3f);
        Assert.True(Vector3.Distance(hangs, body.Position) < 0.01f);
    }

    /// <summary>It is as wide as its wings: a pillar that its middle would pass is in the way of the wing, and it goes over that too</summary>
    [Fact]
    public void ItKeepsItsWingsClearToo()
    {
        using var field = new Field();
        field.Pillar(x: 150, fromZ: 15, toZ: 20, top: 120);

        VoxelBody airliner = field.Named("airliner");
        Photo photo = Take(field, airliner);
        VoxelBody body = photo.Copies[airliner];
        Assert.Equal(airliner.CountSolid(), body.CountSolid());

        var low = new Vector3(0f, 60f, 0f);
        Place(field, photo, Holding(low, Vector3.UnitX));
        Assert.Equal(new[] { ("airliner", Flight.FliesOn) }, field.Said);

        float waited = 0f;
        while (body.Position.X < 190f && waited < 30f)
        {
            field.Run(Frame);
            waited += Frame;

            // Straight on, as it was put; and by the time its wing is at the pillar it is over it
            Assert.Equal(0f, body.Position.Z, 0);
            if (body.Position.X is > 140f and < 165f) Assert.True(body.Position.Y > 124f, $"its wing meets the pillar at {body.Position}");
        }

        Assert.True(body.Position.X >= 190f, $"after {waited:0} s it has got to {body.Position}");
    }

    /// <summary>
    /// What flies is in nobody's way: a helicopter overtakes an airship through the middle of
    /// it. A flyer that hangs where a photograph cut it down is a piece like any other, and the
    /// helicopter goes over it.
    /// </summary>
    [Fact]
    public void AFlyerThatHangsIsInTheWayAndOneThatFliesIsNot()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;
        VoxelBody helicopter = field.Named("helicopter");

        Photo ofTheAirship = Take(field, airship);
        Photo ofTheHelicopter = Take(field, helicopter, metres: 30f);
        VoxelBody slow = ofTheAirship.Copies[airship];
        VoxelBody fast = ofTheHelicopter.Copies[helicopter];

        // The airship ahead, the helicopter behind it, both heading east at one height
        Place(field, ofTheAirship, Holding(new Vector3(60f, 60f, 0f), Vector3.UnitX));
        Place(field, ofTheHelicopter, Holding(new Vector3(0f, 60f, 0f), Vector3.UnitX, metres: 30f));

        field.Run(5f, () => Assert.Equal(60f, fast.Position.Y, 2));
        Assert.True(fast.Position.X > slow.Position.X, $"the helicopter is at {fast.Position}, the airship at {slow.Position}");

        // The same again, but the airship has lost its tail half to a photograph and hangs
        using var other = new Field();
        airship = other.Sky.Airship;
        helicopter = other.Named("helicopter");

        ofTheAirship = Take(other, airship);
        ofTheHelicopter = Take(other, helicopter, metres: 30f);
        slow = ofTheAirship.Copies[airship];
        fast = ofTheHelicopter.Copies[helicopter];

        Place(other, ofTheAirship, Holding(new Vector3(60f, 60f, 0f), Vector3.UnitX));
        Photograph.Hole hole = Photograph.Hole.Carve(other, Frame_(slow, 90f, -14f, 0.2f).Volume, PreciseReach);
        Assert.Contains(slow, other.Sky.Aloft);
        Assert.Empty(other.Sky.Grounded);

        other.Sky.CutOut(hole);
        Assert.InRange(slow.CountSolid(), 1, (int)(airship.CountSolid() * Sky.Enough) - 1);

        // It flies no more: the sky says so, for whoever lets things fall
        Assert.Same(slow, Assert.Single(other.Sky.Grounded));
        Assert.DoesNotContain(slow, other.Sky.Aloft);
        Assert.True(other.Sky.Flies(slow));
        Assert.Contains(airship, other.Sky.Aloft);

        Vector3 hangs = slow.Position;
        Place(other, ofTheHelicopter, Holding(new Vector3(0f, 60f, 0f), Vector3.UnitX, metres: 30f));

        float highest = 0f;
        other.Run(8f, () =>
        {
            Assert.False(slow.OverlapsBox(new Raylib_cs.BoundingBox(fast.Position - new Vector3(1f), fast.Position + new Vector3(1f))), $"the helicopter is in the airship at {fast.Position}");
            highest = MathF.Max(highest, fast.Position.Y);
        });

        Assert.Equal(hangs, slow.Position);
        Assert.True(highest > 60f + 8f, $"the helicopter got no higher than {highest:0.0}");
        Assert.True(fast.Position.X > hangs.X + 30f, $"the helicopter is at {fast.Position}");
    }

    /// <summary>A block of something, standing in the air squarely to a flyer: it comes into a picture like anything else, and goes down with it</summary>
    private static VoxelBody Block(Field field, Vector3 at, VoxelBody squareTo)
    {
        var block = new VoxelBody("block", VoxelBody.ChunkSize, 1f) { Position = at, Orientation = squareTo.Orientation };

        for (int z = 0; z < VoxelBody.ChunkSize; z++)
        for (int y = 0; y < VoxelBody.ChunkSize; y++)
        for (int x = 0; x < VoxelBody.ChunkSize; x++)
            block.Set(x, y, z, BlockRegistry.Stone);

        field.AddBody(block);
        return block;
    }

    /// <summary>
    /// What came down with it in the same print can leave it no room: a wall right in front
    /// of its nose and a ceiling right over it. Then it waits; and once the wall is gone, the
    /// way a photograph that cuts it out takes it away, it flies.
    /// </summary>
    [Fact]
    public void BoxedInByWhatCameWithItItWaitsUntilItsWayIsFree()
    {
        using var field = new Field();
        VoxelBody helicopter = field.Named("helicopter");
        Vector3 nose = helicopter.DirectionToWorld(Vector3.UnitX);

        VoxelBody wall = Block(field, helicopter.Position + nose * (5.5f + 16f), helicopter);
        VoxelBody ceiling = Block(field, helicopter.Position + Vector3.UnitY * (4f + 16f), helicopter);

        Photo photo = Take(field, helicopter, metres: 30f);
        VoxelBody body = photo.Copies[helicopter];

        var low = new Vector3(0f, 60f, 0f);
        Place(field, photo, Holding(low, Vector3.UnitX, metres: 30f));
        Assert.Equal(new[] { ("helicopter", Flight.NoRoom) }, field.Said);

        Vector3 put = body.Position;
        field.Run(4f);
        Assert.True(Vector3.Distance(put, body.Position) < 0.01f, $"it moved to {body.Position}");

        // With only the ceiling gone it climbs out over the wall; with the wall gone too it is away at once
        field.RemoveBody(photo.Copies[ceiling]);
        field.Run(1f);
        Assert.True(body.Position.Y > put.Y + 4f, $"it is at {body.Position}");
        Assert.True(body.Position.X < put.X + 2f, $"it is at {body.Position}");

        field.RemoveBody(photo.Copies[wall]);
        float height = body.Position.Y;
        field.Run(3f);

        Assert.True(body.Position.X > put.X + 50f, $"it got to {body.Position}");
        Assert.Equal(height, body.Position.Y, 2);
    }

    [Fact]
    public void TheGameSaysWhatBecameOfTheFlyersInAPrint()
    {
        string flies = InstantCameraGame.WhatFliesOn(new[] { ("airship", Flight.FliesOn), ("gull", Flight.FliesOn), ("gull", Flight.FliesOn), ("helicopter", Flight.TooLittle) });
        string waits = InstantCameraGame.WhatFliesOn(new[] { ("airship", Flight.NoRoom), ("gull", Flight.TooLittle) });
        string stays = InstantCameraGame.WhatFliesOn(new[] { ("helicopter", Flight.TooLittle) });

        // Whatever flies is named, once; if nothing does, what waits; and only then what there is too little of
        Assert.Equal("Flying on from here: the airship and the gull", flies);
        Assert.Equal("No room here for the airship to fly: it waits until its way is free", waits);
        Assert.Equal("Too little of the helicopter in the picture to fly", stays);
    }

    [Fact]
    public void AFlyerCutToPiecesHangsWhereItWasUntilItIsPutBack()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;
        field.Run(1f);

        // All of it is in the frame: nothing is left of it in the world
        Photograph.Hole hole = Photograph.Hole.Carve(field, Frame_(airship, 90f, 0f, 0.45f).Volume, PreciseReach);
        field.Sky.CutOut(hole);

        Assert.True(airship.IsEmpty);
        Assert.DoesNotContain(airship, field.All);

        Vector3 hangs = airship.Position;
        field.Run(3f);
        Assert.Equal(hangs, airship.Position);

        hole.Fill();
        field.Sky.FilledIn(hole);

        Assert.Contains(airship, field.All);
        field.Run(3f);
        Assert.InRange(Vector3.Distance(hangs, airship.Position), 22f, 30f);
    }

    [Fact]
    public void AFlyerThatLostALittleFliesOn()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;
        int whole = airship.CountSolid();

        // A narrow frame through its tail
        Photograph.Hole hole = Photograph.Hole.Carve(field, Frame_(airship, 90f, -24f, 0.02f).Volume, PreciseReach);
        field.Sky.CutOut(hole);

        Assert.InRange(airship.CountSolid(), (int)(whole * Sky.Enough), whole - 1);

        Vector3 was = airship.Position;
        field.Run(3f);
        Assert.InRange(Vector3.Distance(was, airship.Position), 22f, 30f);
    }

    /// <summary>A print that goes down on a flyer cuts into it like a photograph that cuts out, and taking the print back makes it whole</summary>
    [Fact]
    public void APrintPutDownOnAFlyerGroundsItAndTakenBackLetsItFlyAgain()
    {
        using var field = new Field();
        VoxelBody airship = field.Sky.Airship;
        VoxelBody gull = field.Named("gull");
        int whole = airship.CountSolid();

        // A picture of a gull, put down so that its frame takes in the airship
        Photo photo = Take(field, gull, metres: 90f);
        (CameraPose onTheAirship, _, _) = Frame_(airship, 90f, 0f, 0.45f);

        Photograph.Placement placement = Place(field, photo, onTheAirship);
        Assert.True(airship.CountSolid() < whole * Sky.Enough);

        Vector3 hangs = airship.Position;
        field.Run(2f);
        Assert.Equal(hangs, airship.Position);

        TakeBack(field, placement);
        Assert.Equal(whole, airship.CountSolid());

        field.Run(2f);
        Assert.True(Vector3.Distance(hangs, airship.Position) > 12f);
    }
}
