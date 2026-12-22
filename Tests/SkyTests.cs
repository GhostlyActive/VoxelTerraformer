using System.Numerics;
using Games.InstantCamera;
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
