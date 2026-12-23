using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// The freeway on its stilts, read back block by block out of the city the generator builds:
/// the slab from its unfinished end in the west to the tunnel in the east, the pillars and
/// what they leave free, the truss over the river, the lamps and the signs.
/// </summary>
public class FreewayTests
{
    private const int Deck = Freeway.Deck;
    private const int Street = CityTerrain.CityLevel;

    private static readonly BuiltCity City = new();
    private static readonly Freeway Road = City.Generator.Landmark<Freeway>();

    private static CityMaterials Materials => City.Materials;
    private static int Middle => Road.Middle;

    /// <summary>Where the slab ends in the west, and where the land has risen to it in the east</summary>
    private const int SlabWest = Freeway.West - Freeway.Overhang;
    private const int OnStiltsUntil = 1300;

    private static readonly int[] Lanes = { -9, -8, -6, -5, -3, -2, 1, 2, 4, 5, 7, 8 };
    private static readonly int[] Lines = { -7, -4, 3, 6 };

    private static bool PillarRow(int x) => CityGrid.FloorMod(x - Freeway.FirstPillar, Freeway.Bay) < 2;

    private static bool OverTheRiver(int x) => x > Road.RiverSpan.West + 1 && x < Road.RiverSpan.East;

    [Fact]
    public void ItRunsOverItsBoulevardFromEndToEnd()
    {
        Assert.Equal(CityGrid.LineZ(Freeway.Boulevard), Middle);
        Assert.True(CityGrid.IsBoulevard(false, Freeway.Boulevard));
        Assert.Equal(Freeway.HalfWide, CityGrid.HalfWidth(false, Freeway.Boulevard));

        // The boulevard is a street of the plain for as long as the freeway is on stilts
        for (int x = SlabWest; x <= OnStiltsUntil; x += 7)
            Assert.Equal(Street, CityTerrain.Sample(x, Middle).Ground);

        // Nine rows of air between the boulevard and the beams: lamps, palms and all fit under it
        Assert.Equal(Street + 9, Deck);
    }

    [Fact]
    public void TheSlabIsUnbrokenAndItsLanesAreFree()
    {
        for (int x = SlabWest; x < Freeway.TunnelMouth; x++)
        {
            for (int across = -Freeway.HalfWide; across < Freeway.HalfWide; across++)
                Assert.True(City.Solid(x, Deck, Middle + across), $"a hole in the slab at {x}, {across}");

            // Asphalt in the lanes, and between them paint or asphalt in turn
            foreach (int lane in Lanes) Assert.Equal(Materials.Asphalt, City.At(x, Deck, Middle + lane));
            foreach (int line in Lines)
                Assert.Equal(CityGrid.FloorMod(x, 8) < 3 ? Materials.RoadPaint : Materials.Asphalt, City.At(x, Deck, Middle + line));

            // Nothing in the way for four rows over the road, but the barrier where it ends
            if (x == SlabWest + 1) continue;

            foreach (int lane in Lanes)
                for (int up = 1; up <= 4; up++)
                    Assert.Equal(BlockRegistry.Air, City.At(x, Deck + up, Middle + lane));
        }
    }

    [Fact]
    public void AWallRunsAlongEitherEdgeAndDownTheMiddle()
    {
        for (int x = SlabWest + 2; x <= OnStiltsUntil; x += 3)
        {
            foreach (int across in new[] { -Freeway.HalfWide, -1, 0, Freeway.HalfWide - 1 })
            {
                Assert.Equal(Materials.Concrete, City.At(x, Deck, Middle + across));
                Assert.Equal(Materials.Concrete, City.At(x, Deck + 1, Middle + across));
            }
        }
    }

    [Fact]
    public void ThePillarsStandOnTheSidewalksAndTheBoulevardRunsOnBetweenThem()
    {
        int rows = 0;

        for (int x = Freeway.West; x <= OnStiltsUntil; x++)
        {
            bool stands = PillarRow(x) && !OverTheRiver(x);
            if (stands && PillarRow(x - 1)) rows++;

            // On the two outer rows of either sidewalk, from the pavement to the beam; and a beam across on every row
            foreach (int across in new[] { -10, -9, 8, 9 })
            {
                if (City.Generator.Landmark<River>().Covers(x, Middle + across)) continue;

                for (int y = Deck - 3; y < Deck - 1; y++)
                    Assert.Equal(stands ? Materials.Concrete : BlockRegistry.Air, City.At(x, y, Middle + across));

                if (stands) Assert.Equal(Materials.Concrete, City.At(x, Street, Middle + across));
            }

            for (int across = -Freeway.HalfWide; across < Freeway.HalfWide; across++)
                Assert.Equal(PillarRow(x) ? Materials.Concrete : BlockRegistry.Air, City.At(x, Deck - 1, Middle + across));

            // The row of the sidewalk next to the kerb stays free: that is where people walk, and the lamps stand
            Assert.Equal(BlockRegistry.Air, City.At(x, Deck - 3, Middle - 8));
            Assert.Equal(BlockRegistry.Air, City.At(x, Deck - 3, Middle + 7));

            // The road underneath: nothing from the asphalt up to the beams
            if (City.Generator.Landmark<River>().Covers(x, Middle)) continue;

            for (int across = -7; across <= 6; across++)
            for (int y = Street; y < Deck - 1; y++)
                Assert.Equal(BlockRegistry.Air, City.At(x, y, Middle + across));
        }

        // A row every twenty-four metres, less the four the river has no room for
        Assert.Equal((OnStiltsUntil - Freeway.West) / Freeway.Bay + 1 - 4, rows);
    }

    [Fact]
    public void NoPillarStandsInAStreetThatCrossesUnderneath()
    {
        for (int index = -9; index <= 13; index++)
        {
            int line = CityGrid.LineX(index);
            int half = CityGrid.HalfWidth(true, index);

            for (int x = line - half; x < line + half; x++)
                Assert.False(PillarRow(x), $"a row of pillars at {x}, in the street on line {index}");
        }
    }

    [Fact]
    public void OverTheRiverATrussCarriesItAndNothingStandsInTheBed()
    {
        (int west, int east) = Road.RiverSpan;
        Box river = City.Generator.Landmark<River>().Bounds;

        // The pillars on either bank stand clear of the river, a whole number of bays apart
        Assert.True(west + 1 < river.MinX && east > river.MaxX);
        Assert.True(PillarRow(west) && PillarRow(east));
        Assert.Equal(5 * Freeway.Bay, east - west);

        for (int x = west + 2; x < east; x++)
        {
            int along = x - west;

            // Posts every eight metres on either edge, a chord along their tops, and a strut rising from each to the next
            foreach (int edge in new[] { -Freeway.HalfWide, Freeway.HalfWide - 1 })
            {
                Assert.Equal(Materials.Steel, City.At(x, Deck + 7, Middle + edge));

                for (int up = 2; up <= 6; up++)
                {
                    bool steel = along % 8 == 0 || along % 8 == up;
                    Assert.Equal(steel ? Materials.Steel : BlockRegistry.Air, City.At(x, Deck + up, Middle + edge));
                }
            }

            // A beam across the road over every post; six rows of air under it
            foreach (int lane in Lanes)
            {
                Assert.Equal(along % 8 == 0 ? Materials.Steel : BlockRegistry.Air, City.At(x, Deck + 7, Middle + lane));
                Assert.Equal(BlockRegistry.Air, City.At(x, Deck + 5, Middle + lane));
            }

            // No pillar comes down from it
            Assert.Equal(BlockRegistry.Air, City.At(x, Deck - 3, Middle - 10));
            Assert.Equal(BlockRegistry.Air, City.At(x, Deck - 3, Middle + 9));
        }

        // Outside the span there is no truss
        Assert.Equal(BlockRegistry.Air, City.At(west - 4, Deck + 7, Middle - Freeway.HalfWide));
        Assert.Equal(BlockRegistry.Air, City.At(east + 4, Deck + 7, Middle + Freeway.HalfWide - 1));
    }

    [Fact]
    public void ALampStandsOnTheMedianInEveryBay()
    {
        int lamps = 0;

        for (int x = SlabWest; x <= OnStiltsUntil; x++)
        {
            bool here = CityGrid.FloorMod(x, Freeway.Bay) == 0;

            // A sign hangs across the whole road, where no lamp is
            if (City.At(x, Deck + 9, Middle + 4) != BlockRegistry.Air) continue;

            Assert.Equal(here ? Materials.Lamp : BlockRegistry.Air, City.At(x, Deck + 6, Middle - 3));
            Assert.Equal(here ? Materials.Lamp : BlockRegistry.Air, City.At(x, Deck + 6, Middle + 2));
            if (!here) continue;

            lamps++;

            // A post from the median up, and an arm from light to light
            for (int up = 2; up <= 6; up++) Assert.Equal(Materials.Steel, City.At(x, Deck + up, Middle));
            for (int across = -2; across <= 1; across++) Assert.Equal(Materials.Steel, City.At(x, Deck + 6, Middle + across));
        }

        // One on every twenty-fourth metre of it
        Assert.Equal(CityGrid.FloorDiv(OnStiltsUntil, Freeway.Bay) - CityGrid.FloorDiv(SlabWest - 1, Freeway.Bay), lamps);
    }

    [Fact]
    public void TheSignsSayItsNumberToWhoeverComesTowardsThem()
    {
        Assert.True(BlockFont.Knows('0'));

        const string number = "101";
        int signs = 0;

        for (int x = SlabWest; x <= OnStiltsUntil; x++)
        {
            // A board is green or white all over its middle row; anything else there is no sign
            byte middleRow = City.At(x, Deck + 9, Middle + 4);
            if (middleRow != Materials.SignGreen && middleRow != Materials.SignWhite) continue;

            signs++;

            // Two boards back to back; the first is read looking east, the second looking west
            bool lookingEast = City.At(x - 1, Deck + 9, Middle + 4) == BlockRegistry.Air;
            Assert.True(PillarRow(x), $"the sign at {x} is not over a row of pillars");

            for (int up = 5; up <= 13; up++)
            for (int across = -9; across <= 8; across++)
            {
                int fromTheLeft = lookingEast ? across + 9 : 8 - across;
                int row = 12 - up;

                bool dot = fromTheLeft < 17 && fromTheLeft % 6 < 5 && BlockFont.Dot(number[fromTheLeft / 6], fromTheLeft % 6, row);
                Assert.Equal(dot ? Materials.SignWhite : Materials.SignGreen, City.At(x, Deck + up, Middle + across));
            }

            // On a post at either edge, and high enough to drive under
            Assert.Equal(Materials.Steel, City.At(x, Deck + 8, Middle - Freeway.HalfWide));
            Assert.Equal(Materials.Steel, City.At(x, Deck + 8, Middle + Freeway.HalfWide - 1));
            Assert.Equal(BlockRegistry.Air, City.At(x, Deck + 4, Middle + 4));
        }

        // Five signs, two boards each
        Assert.Equal(10, signs);
    }

    [Fact]
    public void InTheWestItStopsAndTheSteelOfTheNextSpanSticksOut()
    {
        // The last pillars, and a third of a bay of slab beyond them
        Assert.True(PillarRow(Freeway.West));
        Assert.Equal(Materials.Concrete, City.At(Freeway.West, Deck - 3, Middle - 10));
        Assert.NotEqual(Materials.Concrete, City.At(Freeway.West - Freeway.Bay, Deck - 3, Middle - 10));
        Assert.True(City.Solid(SlabWest, Deck, Middle + 4));

        // A barrier in warning colours right across the end of the road
        for (int across = -9; across <= 8; across++)
        for (int up = 1; up <= 2; up++)
        {
            byte expected = CityGrid.FloorMod(across + up, 2) == 0 ? Materials.CentreLine : Materials.Steel;
            Assert.Equal(expected, City.At(SlabWest + 1, Deck + up, Middle + across));
        }

        // Beyond the slab: rods of rusty steel, three blocks long, and then nothing but the boulevard below
        for (int across = -Freeway.HalfWide; across < Freeway.HalfWide; across++)
        {
            bool rod = CityGrid.FloorMod(across + Freeway.HalfWide, 3) == 1;

            for (int x = SlabWest - 3; x < SlabWest; x++)
                Assert.Equal(rod, City.At(x, Deck, Middle + across) == Materials.Rust);

            // A palm of the boulevard may reach in there with a leaf, but nothing of the freeway does
            Assert.DoesNotContain(City.At(SlabWest - 4, Deck, Middle + across), new[] { Materials.Rust, Materials.Asphalt, Materials.Concrete });
        }

        for (int across = -7; across <= 6; across++)
            Assert.Equal(Street, City.Top(SlabWest - 20, Middle + across));
    }

    [Fact]
    public void InTheEastItGoesThroughACutAndIntoATunnel()
    {
        // In the cut the road lies under the open sky, lower than the land on either side
        int inTheCut = Freeway.TunnelMouth - 60;
        Assert.True(CityTerrain.Sample(inTheCut, Middle).Ground > Deck);

        foreach (int lane in Lanes)
        {
            Assert.Equal(Materials.Asphalt, City.At(inTheCut, Deck, Middle + lane));
            Assert.Equal(Deck + 1, City.Top(inTheCut, Middle + lane));
        }

        Assert.Equal(Materials.Concrete, City.At(inTheCut, Deck + 1, Middle));
        Assert.True(City.Top(inTheCut, Middle - Freeway.HalfWide - 2) > Deck + 1);

        // The mouth: concrete to either side and over the top
        int mouth = Freeway.TunnelMouth;
        for (int up = 1; up <= 8; up++)
        {
            Assert.Equal(Materials.Concrete, City.At(mouth, Deck + up, Middle - Freeway.HalfWide));
            Assert.Equal(Materials.Concrete, City.At(mouth, Deck + up, Middle + Freeway.HalfWide - 1));
        }

        foreach (int lane in Lanes)
        {
            Assert.Equal(Materials.Concrete, City.At(mouth, Deck + 7, Middle + lane));
            Assert.Equal(Materials.Concrete, City.At(mouth, Deck + 8, Middle + lane));
            Assert.Equal(BlockRegistry.Air, City.At(mouth, Deck + 6, Middle + lane));
        }

        // Inside: the road, six rows of air, a roof with a lamp every twelve metres, and the hill on top
        for (int x = mouth + 2; x <= Freeway.East; x++)
        {
            foreach (int lane in Lanes)
            {
                Assert.True(City.Solid(x, Deck, Middle + lane));
                for (int up = 1; up <= 6; up++) Assert.Equal(BlockRegistry.Air, City.At(x, Deck + up, Middle + lane));
                Assert.Equal(Materials.Concrete, City.At(x, Deck + 7, Middle + lane));
            }

            Assert.Equal(x % 12 == 0 ? Materials.Lamp : Materials.Concrete, City.At(x, Deck + 7, Middle));
            Assert.True(City.Top(x, Middle + 4) > Deck + 8, $"the tunnel is open to the sky at {x}");

            // Its walls are the hill itself
            for (int up = 1; up <= 6; up++)
            {
                Assert.True(City.Solid(x, Deck + up, Middle - Freeway.HalfWide));
                Assert.True(City.Solid(x, Deck + up, Middle + Freeway.HalfWide - 1));
            }
        }

        // It ends blind in the rock
        for (int up = 1; up <= 6; up++) Assert.True(City.Solid(Freeway.East + 1, Deck + up, Middle + 4));
    }

    [Fact]
    public void NothingGrowsInItsWayAndItIsAPlaceToStart()
    {
        var plants = new List<Plant>();
        CityPlants.Collect(City.Generator, SlabWest, Middle - Freeway.HalfWide, Freeway.East, Middle + Freeway.HalfWide - 1, plants);
        Assert.Empty(plants);

        // The boulevard north of it keeps its palms
        CityPlants.Collect(City.Generator, -300, CityGrid.LineZ(0) - Freeway.HalfWide, 300, CityGrid.LineZ(0) + Freeway.HalfWide - 1, plants);
        Assert.NotEmpty(plants);

        Assert.True(Road.Covers(0, Middle));
        Assert.False(Road.Covers(0, Middle + Freeway.HalfWide));
        Assert.False(Road.Covers(SlabWest - 30, Middle));

        // On the slab, in a lane, with downtown to look at
        CityStart start = Road.Start!.Value;
        Assert.Equal(Deck + 1, start.Feet.Y);
        Assert.Contains((int)MathF.Floor(start.Feet.Z) - Middle, Lanes);
        Assert.Equal(new Vector2(CityTerrain.Downtown.X, CityTerrain.Downtown.Y), new Vector2(start.LookAt!.Value.X, start.LookAt.Value.Z));
    }
}
