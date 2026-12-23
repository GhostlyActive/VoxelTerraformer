using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>The city as the generator builds it, read back block by block: a chunk is generated when it is first asked about, and kept</summary>
internal sealed class BuiltCity
{
    public const int Height = 256;

    private readonly Dictionary<ChunkCoord, byte[]> _chunks = new();

    public CityGenerator Generator { get; } = new();
    public CityMaterials Materials => Generator.Materials;

    public byte[] Chunk(int chunkX, int chunkZ)
    {
        var coord = new ChunkCoord(chunkX, chunkZ);
        if (_chunks.TryGetValue(coord, out byte[]? blocks)) return blocks;

        blocks = new byte[World.Chunk.Size * Height * World.Chunk.Size];
        Generator.Generate(coord, blocks, Height);
        _chunks[coord] = blocks;
        return blocks;
    }

    public byte At(int x, int y, int z)
    {
        int chunkX = CityGrid.FloorDiv(x, World.Chunk.Size);
        int chunkZ = CityGrid.FloorDiv(z, World.Chunk.Size);
        return Chunk(chunkX, chunkZ)[World.Chunk.Index(x - chunkX * World.Chunk.Size, y, z - chunkZ * World.Chunk.Size)];
    }

    public bool Solid(int x, int y, int z) => BlockRegistry.IsSolid(At(x, y, z));

    /// <summary>The first free row of a column: the one above its highest block</summary>
    public int Top(int x, int z)
    {
        int y = Height - 1;
        while (y > 0 && At(x, y, z) == BlockRegistry.Air) y--;
        return y + 1;
    }
}

/// <summary>
/// What stands at fixed places in the city: the lettering, the pier, the river and the rest.
/// Each is asked block by block what it makes of its box, chunk by chunk and in any order, so
/// what the tests read here is what the player walks into.
/// </summary>
public class LandmarkTests
{
    private static readonly BuiltCity City = new();
    private static CityMaterials Materials => City.Materials;

    private static IEnumerable<Landmark> Sights => City.Generator.Landmarks.Where(landmark => landmark.Start != null);

    [Fact]
    public void EverySightIsAPlaceToStandAndSomethingToLookAt()
    {
        var places = new HashSet<string>();

        foreach (Landmark sight in Sights)
        {
            CityStart start = sight.Start!.Value;
            int x = (int)MathF.Floor(start.Feet.X);
            int y = (int)MathF.Floor(start.Feet.Y);
            int z = (int)MathF.Floor(start.Feet.Z);

            Assert.True(City.Solid(x, y - 1, z), $"{start.Place}: nothing to stand on at {start.Feet}");
            Assert.Equal(BlockRegistry.Air, City.At(x, y, z));
            Assert.Equal(BlockRegistry.Air, City.At(x, y + 1, z));

            Assert.True(start.LookAt.HasValue, $"{start.Place}: nothing to look at");
            Assert.True(Vector3.Distance(start.LookAt!.Value, start.Feet) > 10f);
            Assert.True(places.Add(start.Place), $"two sights are called {start.Place}");
        }

        Assert.Equal(8, places.Count);
    }

    /// <summary>The landmark starts are drawn often enough to be found, and the rest of the city still comes up</summary>
    [Fact]
    public void AGameStartsAtASightAboutEveryThirdTime()
    {
        var random = new Random(11);
        var sights = Sights.Select(sight => sight.Start!.Value.Place).ToHashSet();
        var seen = new HashSet<string>();
        int atASight = 0;

        const int games = 400;
        for (int i = 0; i < games; i++)
        {
            string place = City.Generator.PickStart(random).Place;
            if (!sights.Contains(place)) continue;

            atASight++;
            seen.Add(place);
        }

        Assert.InRange(atASight, games / 5, games * 2 / 5);
        Assert.Equal(sights.Count, seen.Count);
    }

    [Fact]
    public void ALandmarkComesOutTheSameWhateverWasBuiltBeforeAndOnWhateverThread()
    {
        var harbour = new ChunkCoord(CityGrid.FloorDiv(Harbour.ShipWest, Chunk.Size), CityGrid.FloorDiv(Harbour.Front - 4, Chunk.Size));
        var river = new ChunkCoord(CityGrid.FloorDiv(386, Chunk.Size), CityGrid.FloorDiv(CityGrid.LineZ(3), Chunk.Size));

        byte[] Generate(ChunkCoord coord)
        {
            var blocks = new byte[Chunk.Size * BuiltCity.Height * Chunk.Size];
            City.Generator.Generate(coord, blocks, BuiltCity.Height);
            return blocks;
        }

        byte[] first = Generate(harbour);
        Generate(river);
        byte[] again = Generate(harbour);

        byte[] elsewhere = Array.Empty<byte>();
        var worker = new Thread(() => elsewhere = Generate(harbour));
        worker.Start();
        worker.Join();

        Assert.Equal(first, again);
        Assert.Equal(first, elsewhere);
        Assert.Contains(Materials.Planks, Generate(new ChunkCoord(-2, 37)));
    }

    /// <summary>
    /// A sight is asked about one column after another, in no order at all: what it said of
    /// the last must not colour what it says of the next
    /// </summary>
    [Fact]
    public void ASightSaysTheSameOfAColumnWhateverItWasAskedBefore()
    {
        Harbour harbour = City.Generator.Landmark<Harbour>();

        // On the quay, and straight north of there behind the beach, where the yard has ended
        int x = Harbour.West + 40;
        int quay = Harbour.Front - 5;
        int slope = CityTerrain.SouthShore(x) - 90;

        Assert.True(harbour.Bounds.Holds(x, slope));
        Assert.True(harbour.Covers(x, quay));
        Assert.False(harbour.Covers(x, slope));
        Assert.True(harbour.Covers(x, quay));
    }

    [Fact]
    public void NothingGrowsWhereASightStands()
    {
        foreach (Landmark landmark in City.Generator.Landmarks)
        {
            Box box = landmark.Bounds;
            var plants = new List<Plant>();
            CityPlants.Collect(City.Generator, box.MinX - 6, box.MinZ - 6, box.MaxX + 7, box.MaxZ + 7, plants);

            Assert.DoesNotContain(plants, plant => landmark.Covers(plant.X, plant.Z));
        }
    }

    [Fact]
    public void TheLettersOnTheHillSpellTheirWord()
    {
        HillsideSign sign = City.Generator.Landmark<HillsideSign>();
        Assert.All(HillsideSign.Word, character => Assert.True(BlockFont.Knows(character), $"the font has no {character}"));

        for (int letter = 0; letter < HillsideSign.Word.Length; letter++)
        for (int row = 0; row < BlockFont.Height; row++)
        {
            int y = sign.FootOf(letter) + (BlockFont.Height - 1 - row) * HillsideSign.Dot;

            // Every dot of the font is two blocks by two, and all four are there or none
            for (int column = 0; column < BlockFont.Width; column++)
            for (int part = 0; part < HillsideSign.Dot * HillsideSign.Dot; part++)
            {
                int x = HillsideSign.LetterWest(letter) + column * HillsideSign.Dot + part % HillsideSign.Dot;
                bool white = City.At(x, y + part / HillsideSign.Dot, HillsideSign.Face) == Materials.SignWhite;

                Assert.True(BlockFont.Dot(HillsideSign.Word[letter], column, row) == white,
                    $"letter {letter} '{HillsideSign.Word[letter]}', dot {column},{row}");
            }

            // And between two letters there is air
            for (int x = HillsideSign.LetterWest(letter) + HillsideSign.LetterWidth; x < HillsideSign.LetterWest(letter + 1); x++)
                Assert.NotEqual(Materials.SignWhite, City.At(x, y, HillsideSign.Face));
        }

        Assert.True(HillsideSign.LetterWest(1) - HillsideSign.LetterWest(0) > HillsideSign.LetterWidth);
    }

    /// <summary>Each letter stands on the ground or on stilts down to it, and none is sunk into the hill</summary>
    [Fact]
    public void EveryLetterHasItsFeetOnTheHill()
    {
        HillsideSign sign = City.Generator.Landmark<HillsideSign>();

        for (int letter = 0; letter < HillsideSign.Word.Length; letter++)
        {
            if (HillsideSign.Word[letter] == ' ') continue;

            int west = HillsideSign.LetterWest(letter);
            int foot = sign.FootOf(letter);

            for (int x = west; x < west + HillsideSign.LetterWidth; x++)
                Assert.True(CityTerrain.Sample(x, HillsideSign.Face).Ground <= foot, $"letter {letter} is sunk into the hill at {x}");

            // Under its western edge it is solid all the way down: the letter, a stilt, or the hill
            for (int y = CityTerrain.Sample(west, HillsideSign.Face).Ground - 1; y < foot; y++)
                Assert.True(City.Solid(west, y, HillsideSign.Face), $"letter {letter} hangs in the air at row {y}");
        }
    }

    [Fact]
    public void ThePierRunsFromTheEndOfTheStreetOutOverTheWater()
    {
        Pier pier = City.Generator.Landmark<Pier>();

        // The promenade: paved, and no step on it higher than a block
        int last = City.Top(pier.X, pier.StreetEnd);
        Assert.Equal(CityTerrain.CityLevel, last);

        for (int z = pier.StreetEnd + 1; z < pier.LandEnd; z++)
        {
            int top = City.Top(pier.X, z);
            Assert.InRange(top - last, -1, 1);
            Assert.Equal(Materials.Concrete, City.At(pier.X, top - 1, z));
            last = top;
        }

        Assert.InRange(Pier.DeckRow + 1 - last, -1, 1);

        // The planks, with room to walk on them all the way out
        for (int z = pier.LandEnd; z <= pier.SeaEnd - 1; z++)
        {
            Assert.Contains(City.At(pier.X, Pier.DeckRow, z), new[] { Materials.Planks, Materials.PlanksDark });
            Assert.Equal(BlockRegistry.Air, City.At(pier.X, Pier.DeckRow + 1, z));
            Assert.Equal(BlockRegistry.Air, City.At(pier.X, Pier.DeckRow + 2, z));
        }

        // Out there it stands on piles: under the planks air, and under that the sea
        Assert.True(pier.SeaEnd - CityTerrain.SouthShore(pier.X) > 100);
        Assert.Equal(BlockRegistry.Air, City.At(pier.X + 3, Pier.DeckRow - 1, pier.SeaEnd - 21));
        Assert.Equal(Materials.Sea, City.At(pier.X + 3, CityTerrain.SeaLevel - 1, pier.SeaEnd - 21));
        Assert.Equal(Materials.PlanksDark, City.At(pier.X, CityTerrain.SeaLevel + 1, CityGrid.FloorDiv(pier.SeaEnd - 20, 8) * 8));
    }

    [Fact]
    public void TheRiverRunsDownhillFromItsCulvertsIntoTheSea()
    {
        River river = City.Generator.Landmark<River>();
        Box box = river.Bounds;
        int middle = (box.MinX + box.MaxX + 1) / 2;

        // The wall it starts at, and one of the two holes in it
        Assert.True(City.At(middle, CityTerrain.CityLevel - 2, box.MinZ) == Materials.Concrete, "no wall at the head of the river");
        Assert.True(City.At(middle + 8, river.BedAt(box.MinZ), box.MinZ) == Materials.Window, "no culvert in the wall");

        int bed = int.MaxValue;
        int wet = 0;

        for (int z = box.MinZ + 1; z <= box.MaxZ && !CityTerrain.Sample(middle, z).IsSea; z++)
        {
            Assert.True(river.BedAt(z) <= bed, $"the bed rises at {z}");
            bed = river.BedAt(z);

            // Water in the groove, level with the bed, and nothing standing in it
            Assert.True(City.At(middle, bed - 1, z) == Materials.Sea, $"the groove is dry at {z}");
            Assert.True(City.At(middle, bed, z) == BlockRegistry.Air, $"something stands in the groove at {z}");
            // At its mouth the shore runs across it at a slant: where the sea already is, the bed is the sea's
            if (!CityTerrain.Sample(middle + 10, z).IsSea)
                Assert.True(City.At(middle + 10, bed - 1, z) == Materials.Concrete, $"the bed is not concrete at {z}");
            wet++;
        }

        Assert.True(bed == CityTerrain.SeaLevel, $"the river reaches the sea with its bed at row {bed}");
        Assert.True(wet > 1500, $"the river is {wet} m long");
    }

    /// <summary>The river takes its column of blocks from its head southwards; north of there the column is city like any other</summary>
    [Fact]
    public void NorthOfItsHeadTheRiversColumnIsBuiltOn()
    {
        Box box = City.Generator.Landmark<River>().Bounds;
        CityBlock head = CityGrid.Block(CityPlan.RiverBlockX, CityPlan.RiverHeadBlockZ);

        Assert.Equal(head.MinZ, box.MinZ);
        Assert.Equal(head.MinX, box.MinX);
        Assert.Equal(head.MaxX - 1, box.MaxX);

        for (int blockZ = CityPlan.RiverHeadBlockZ; blockZ <= CityPlan.RiverHeadBlockZ + 10; blockZ++)
            Assert.Equal(BlockKind.Sight, CityPlan.KindOf(CityGrid.Block(CityPlan.RiverBlockX, blockZ)));

        Assert.NotEqual(BlockKind.Sight, CityPlan.KindOf(CityGrid.Block(CityPlan.RiverBlockX, CityPlan.RiverHeadBlockZ - 1)));
        Assert.NotEqual(BlockKind.Sight, CityPlan.KindOf(CityGrid.Block(CityPlan.RiverBlockX, CityPlan.RiverHeadBlockZ - 2)));
    }

    [Fact]
    public void TheRiverIsAsDeepAsAHouseAndItsBanksCanBeClimbed()
    {
        River river = City.Generator.Landmark<River>();
        Box box = river.Bounds;
        int z = CityGrid.LineZ(1) + 40;

        Assert.Equal(CityTerrain.CityLevel - 8, river.BedAt(z));
        Assert.Equal(CityTerrain.CityLevel, City.Top(box.MinX, z));
        Assert.Equal(CityTerrain.CityLevel, City.Top(box.MaxX, z));

        // From the rim down to the bed, a block at a time, on both sides
        for (int x = box.MinX; x < box.MaxX; x++)
            Assert.InRange(City.Top(x + 1, z) - City.Top(x, z), -1, 1);
    }

    [Fact]
    public void EveryStreetCrossesTheRiverOnABridge()
    {
        River river = City.Generator.Landmark<River>();
        Box box = river.Bounds;
        int middle = (box.MinX + box.MaxX + 1) / 2;
        int street = CityTerrain.CityLevel - 1;
        int bridges = 0;

        for (int line = CityPlan.RiverHeadBlockZ + 1; line <= 10; line++)
        {
            int z = CityGrid.LineZ(line);
            if (!CityTerrain.IsPlain(middle, z) || !CityTerrain.IsPlain(middle, z + 12) || !CityTerrain.IsPlain(middle, z - 12)) continue;
            bridges++;

            // The road goes across whole, from bank to bank
            for (int x = box.MinX; x <= box.MaxX; x++)
            {
                Assert.True(City.Solid(x, street, z), $"street {line}: a hole in the road at {x}");
                Assert.Equal(BlockRegistry.Air, City.At(x, street + 1, z));
            }

            // Under the road a deck, and under that the river runs on, between two piers that stand in the bed
            Assert.Equal(Materials.Concrete, City.At(middle, street - 1, z));
            Assert.Equal(Materials.Sea, City.At(middle, river.BedAt(z) - 1, z));
            Assert.Equal(BlockRegistry.Air, City.At(middle, street - 3, z));
            Assert.True(City.Solid(middle + 13, river.BedAt(z), z));
            Assert.True(City.Solid(middle - 14, river.BedAt(z), z));

            // The arch is higher in the middle of the span than beside the pier
            Assert.Equal(BlockRegistry.Air, City.At(middle, street - 2, z));
            Assert.True(City.Solid(middle + 11, street - 2, z));

            // A parapet along the sidewalk, and on it a lamp
            int edge = z;
            while (CityGrid.PavementAt(middle, edge + 1) != Pavement.None) edge++;
            Assert.Equal(Materials.Concrete, City.At(middle, street + 1, edge));
            Assert.Equal(Materials.Lamp, City.At(middle + 6, street + 5, edge));

            // The bridge's own lamps and no others: the street's would stand in the parapet
            int lamps = Enumerable.Range(box.MinX, box.MaxX - box.MinX + 1).Count(x => City.At(x, street + 5, edge) == Materials.Lamp || City.At(x, street + 6, edge) == Materials.Lamp);
            Assert.Equal(6, lamps);
        }

        Assert.True(bridges >= 9, $"{bridges} bridges");
    }

    [Fact]
    public void TheStudioAndTheStadiumHaveABlockEachToThemselves()
    {
        foreach ((int blockX, int blockZ) in new[] { (CityPlan.StudioBlockX, CityPlan.StudioBlockZ), (CityPlan.StadiumBlockX, CityPlan.StadiumBlockZ) })
        {
            CityBlock block = CityGrid.Block(blockX, blockZ);

            Assert.Equal(BlockKind.Sight, CityPlan.KindOf(block));
            Assert.True(CityTerrain.IsPlainArea(block.MinX, block.MinZ, block.MaxX, block.MaxZ));

            for (int z = block.MinZ; z < block.MaxZ; z += 3)
            for (int x = block.MinX; x < block.MaxX; x += 3)
                Assert.True(CityTerrain.IsPlain(x, z), $"block {blockX},{blockZ} is not level at {x},{z}");
        }
    }

    [Fact]
    public void TheBacklotIsAStreetOfFrontsWithNothingBehindThem()
    {
        CityBlock block = CityGrid.Block(CityPlan.StudioBlockX, CityPlan.StudioBlockZ);
        int ground = CityTerrain.CityLevel;

        // The first front of the western row, at its door: a wall one block thick, open air on both sides
        int front = block.MinX + 12;
        int door = block.MinZ + 6 + 4;

        Assert.Equal(Materials.Door, City.At(front, ground + 1, door));
        Assert.True(City.Solid(front, ground + 4, door));
        Assert.Equal(BlockRegistry.Air, City.At(front - 1, ground + 1, door));
        Assert.Equal(BlockRegistry.Air, City.At(front + 1, ground + 1, door));

        // Behind it a strut, from the top of the front down to the ground
        int height = 0;
        while (City.Solid(front, ground + height, door - 3)) height++;
        Assert.InRange(height, 7, 11);
        Assert.Equal(Materials.PlanksDark, City.At(front - 1, ground + height - 2, door - 3));
        Assert.Equal(Materials.PlanksDark, City.At(front - (height - 1), ground, door - 3));

        // The water tower stands over it all
        Assert.True(City.Top(block.MinX + 22, block.MinZ + 64) > ground + 22);
    }

    [Fact]
    public void EverySoundStageCarriesItsNumber()
    {
        CityBlock block = CityGrid.Block(CityPlan.StudioBlockX, CityPlan.StudioBlockZ);
        int wall = block.MinX + 44;
        int[] stagesFrom = { 6, 47, 88 };

        for (int stage = 0; stage < stagesFrom.Length; stage++)
        for (int row = 0; row < BlockFont.Height; row++)
        for (int column = 0; column < BlockFont.Width; column++)
        {
            int z = block.MinZ + stagesFrom[stage] + 23 + column;
            int y = CityTerrain.CityLevel + 3 + (BlockFont.Height - 1 - row);
            bool painted = City.At(wall, y, z) == Materials.Awnings[2];

            Assert.True(BlockFont.Dot((char)('1' + stage), column, row) == painted, $"stage {stage + 1}, dot {column},{row}");
        }
    }

    [Fact]
    public void TheStadiumIsABowlRoundAPitch()
    {
        CityBlock block = CityGrid.Block(CityPlan.StadiumBlockX, CityPlan.StadiumBlockZ);
        int centreX = (block.MinX + block.MaxX) / 2;
        int centreZ = (block.MinZ + block.MaxZ) / 2;
        int ground = CityTerrain.CityLevel;

        Assert.Equal(Materials.Lawn, City.At(centreX + 4, ground - 1, centreZ + 3));
        Assert.Equal(Materials.RoadPaint, City.At(centreX + 4, ground - 1, centreZ));

        // The stands rise from the track to the outer wall, row behind row and never more than a step at a time
        int lastTop = ground;
        var rows = new HashSet<int>();

        for (int x = centreX + 6; x < block.MaxX - 4; x++)
        {
            int top = City.Top(x, centreZ + 10);
            Assert.InRange(top - lastTop, 0, 2);
            lastTop = top;
            rows.Add(top);
        }

        Assert.True(lastTop >= ground + 16, $"the stands end at row {lastTop}");
        Assert.True(rows.Count >= 12, $"{rows.Count} rows of seats");

        // A way in through them on the middle of each side, and a goal at each end of the pitch
        Assert.Equal(BlockRegistry.Air, City.At(block.MaxX - 6, ground + 1, centreZ));
        Assert.Equal(BlockRegistry.Air, City.At(centreX, ground + 1, block.MinZ + 6));
        Assert.Equal(Materials.SignWhite, City.At(centreX + 3, ground + 1, centreZ + 22));
        Assert.Equal(Materials.SignWhite, City.At(centreX, ground + 3, centreZ - 23));

        // And a bank of lamps on a mast in a corner of the block
        Assert.Equal(Materials.Lamp, City.At(block.MinX + 4, ground + 31, block.MinZ + 4));
    }

    [Fact]
    public void TheHarbourHasAShipAfloatAtItsQuay()
    {
        int amidships = Harbour.ShipWest + Harbour.ShipLong / 2;
        int water = CityTerrain.SeaLevel - 1;

        // The quay: concrete from the sea floor up, three metres over the water
        Assert.Equal(Harbour.Level, City.Top(amidships - 80 + 9, Harbour.Front - 12));
        Assert.Equal(Materials.Concrete, City.At(amidships, water, Harbour.Front - 2));

        // Water between the quay and the hull, and on the ship's far side
        Assert.Equal(Materials.Sea, City.At(amidships, water, Harbour.Front + 1));
        Assert.Equal(Materials.Sea, City.At(amidships, water, Harbour.ShipMiddle + Harbour.ShipHalf + 2));

        // The hull lies in the water, and it is not full of it
        Assert.True(City.Solid(amidships, CityTerrain.SeaLevel - Harbour.Draught, Harbour.ShipMiddle));
        Assert.Equal(BlockRegistry.Air, City.At(amidships, water, Harbour.ShipMiddle));
        Assert.True(City.Solid(amidships, water, Harbour.ShipMiddle + Harbour.ShipHalf));

        // The bow comes to a point and the sea closes in front of it
        Assert.True(City.Solid(Harbour.ShipWest + Harbour.ShipLong - 1, CityTerrain.SeaLevel + 2, Harbour.ShipMiddle));
        Assert.Equal(BlockRegistry.Air, City.At(Harbour.ShipWest + Harbour.ShipLong - 1, CityTerrain.SeaLevel + 2, Harbour.ShipMiddle + 2));
        Assert.Equal(Materials.Sea, City.At(Harbour.ShipWest + Harbour.ShipLong + 1, water, Harbour.ShipMiddle));
    }

    /// <summary>The name stands on both bows, and on each it reads from left to right for whoever looks at that side</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheShipsNameReadsForwardsOnBothSides(bool southSide)
    {
        int z = Harbour.ShipMiddle + (southSide ? Harbour.ShipHalf : -Harbour.ShipHalf);
        int length = Harbour.ShipName.Length * (BlockFont.Width + 1) - 1;

        // Seen from the south, left is west; seen from the quay, left is east
        var whiteColumns = Enumerable.Range(Harbour.ShipWest, Harbour.ShipLong)
            .Where(x => Enumerable.Range(0, BlockFont.Height).Any(row => City.At(x, CityTerrain.SeaLevel + row, z) == Materials.SignWhite))
            .ToList();
        int left = southSide ? whiteColumns.Min() : whiteColumns.Max();

        Assert.Equal(length, whiteColumns.Max() - whiteColumns.Min() + 1);

        for (int at = 0; at < length; at++)
        for (int row = 0; row < BlockFont.Height; row++)
        {
            int x = southSide ? left + at : left - at;
            bool white = City.At(x, CityTerrain.SeaLevel + BlockFont.Height - 1 - row, z) == Materials.SignWhite;
            bool dot = BlockFont.Dot(Harbour.ShipName[at / (BlockFont.Width + 1)], at % (BlockFont.Width + 1), row);

            Assert.True(dot == white, $"column {at}, row {row}");
        }
    }

    [Fact]
    public void TheCranesReachOutOverTheShipAndItsCargo()
    {
        int boom = Harbour.Level + 34;

        foreach (int crane in new[] { 748, 800, 852 })
        {
            // Four legs on the quay, the boom over the far side of the ship, and its end over open water
            Assert.True(City.Solid(crane + 8, Harbour.Level + 20, Harbour.Front - 4));
            Assert.True(City.Solid(crane - 8, Harbour.Level + 20, Harbour.Front - 22));
            Assert.True(City.Solid(crane + 3, boom, Harbour.ShipMiddle + Harbour.ShipHalf));
            Assert.True(City.Solid(crane - 3, boom, Harbour.Front + 36));

            // Whatever is stacked on deck stays under the trolley
            for (int z = Harbour.ShipMiddle - Harbour.ShipHalf; z <= Harbour.ShipMiddle + Harbour.ShipHalf; z++)
                Assert.True(City.Top(crane + 9, z) < Harbour.Level + 22, $"the cargo reaches the crane at {z}");
        }
    }

    [Fact]
    public void TheYardIsStackedWithContainersAndHasLanesThroughIt()
    {
        int stacked = 0;
        int open = 0;

        for (int x = Harbour.West + 4; x < Harbour.East - 4; x++)
        {
            int top = City.Top(x, Harbour.Front - 50);
            Assert.True(top >= Harbour.Level && (top - Harbour.Level) % 3 == 0 && top <= Harbour.Level + 12, $"a stack of {top - Harbour.Level} rows at {x}");

            if (top > Harbour.Level) stacked++;
            else open++;
        }

        Assert.True(stacked > 120, $"{stacked} m of containers");
        Assert.True(open > 40, $"{open} m of lane");

        // The lane between the two bands of stacks is open from end to end
        for (int x = Harbour.West; x <= Harbour.East; x++)
            Assert.Equal(Harbour.Level, City.Top(x, Harbour.Front - 41));
    }

    [Fact]
    public void TheLifeguardTowersStandOnTheSandClearOfEverythingElse()
    {
        List<LifeguardTower> towers = City.Generator.Landmarks.OfType<LifeguardTower>().ToList();
        List<Landmark> big = City.Generator.Landmarks.Where(landmark => landmark is not (LifeguardTower or OilPump)).ToList();

        Assert.InRange(towers.Count, 15, 40);

        foreach (LifeguardTower tower in towers)
        {
            Box box = tower.Bounds;
            int x = (box.MinX + box.MaxX) / 2;
            int z = (box.MinZ + box.MaxZ) / 2;
            int ground = CityTerrain.Sample(x, z).Ground;

            Assert.True(CityTerrain.Sample(x, z).IsBeach);
            Assert.DoesNotContain(big, landmark => landmark.Covers(x, z) || landmark.Covers(box.MinX, box.MinZ) || landmark.Covers(box.MaxX, box.MaxZ));

            // A cabin on stilts: its floor three rows up, and open sand between the stilts
            Assert.Equal(Materials.Planks, City.At(x, ground + 3, z));
            Assert.Equal(BlockRegistry.Air, City.At(x, ground + 1, z));
            Assert.Equal(Materials.PlanksDark, City.At(x + 2, ground + 1, z + 2));
        }
    }

    [Fact]
    public void TheOilPumpsStandOnTheSlopeBehindTheWesternBeach()
    {
        List<OilPump> pumps = City.Generator.Landmarks.OfType<OilPump>().ToList();
        Assert.Equal(5, pumps.Count);

        foreach (OilPump pump in pumps)
        {
            Box box = pump.Bounds;
            int x = box.MinX + 7;
            int z = (box.MinZ + box.MaxZ) / 2;
            LandSample land = CityTerrain.Sample(x, z);

            Assert.False(land.IsSea || land.IsBeach || land.IsPlain);

            // The beam is up on its post, and nothing of the pad hangs in the air
            Assert.Equal(Materials.Rust, City.At(x, box.MaxY - 10 + 6, z));
            for (int column = box.MinX; column <= box.MaxX; column++)
                Assert.True(City.Solid(column, CityTerrain.Sample(column, z).Ground, z) || CityTerrain.Sample(column, z).Ground > box.MaxY - 10);
        }
    }

    [Fact]
    public void TheStarsLieInTheSidewalkFromTheGardenToTheRiver()
    {
        int ground = CityTerrain.CityLevel - 1;
        int south = WalkOfStars.Street + CityGrid.RoadHalf(false, 0) + 1;
        int north = WalkOfStars.Street - 1 - CityGrid.RoadHalf(false, 0) - 1;

        foreach (int row in new[] { south, north })
        {
            // A star: brass in the middle, pink to all four sides, dark terrazzo around it
            Assert.Equal(Materials.Gallery.Gold, City.At(4, ground, row));
            Assert.Equal(Materials.Star, City.At(3, ground, row));
            Assert.Equal(Materials.Star, City.At(5, ground, row));
            Assert.Equal(Materials.Star, City.At(4, ground, row - 1));
            Assert.Equal(Materials.Star, City.At(4, ground, row + 1));
            Assert.Equal(Materials.Terrazzo, City.At(3, ground, row + 1));
            Assert.Equal(Materials.Terrazzo, City.At(7, ground, row));
        }

        // At a corner, where the sidewalk of a cross street comes in, there is no star and no terrazzo
        Assert.Equal(Materials.Sidewalk, City.At(CityGrid.LineX(1) + CityGrid.RoadHalf(true, 1), ground, south));
        Assert.Equal(Materials.Sidewalk, City.At(CityGrid.LineX(1) - CityGrid.RoadHalf(true, 1) - 1, ground, north));

        // The road between them is a road, and past the river the sidewalk is a sidewalk again
        Assert.Equal(Materials.Asphalt, City.At(4, ground, WalkOfStars.Street + 2));
        Assert.Equal(Materials.Sidewalk, City.At(WalkOfStars.To + 60, ground, south));
        Assert.Equal(Materials.Sidewalk, City.At(WalkOfStars.From - 60, ground, south));
        Assert.Equal(Materials.Sidewalk, City.At(4, ground, CityGrid.LineZ(3) + CityGrid.RoadHalf(false, 3) + 1));

        // The boulevard's palms stand between the stars, not on them
        var palms = new List<Plant>();
        CityPlants.Collect(City.Generator, -38, south - 1, 42, south + 2, palms);

        Assert.True(palms.Count >= 3, $"{palms.Count} palms");
        Assert.All(palms, palm => Assert.Equal(Materials.Terrazzo, City.At(palm.X, ground, palm.Z)));
    }
}

/// <summary>
/// The lamps down the streets: posts on the kerbside row of every sidewalk. They are built
/// into the ground of the city column by column, so the rule that places them has to agree
/// with the street grid everywhere.
/// </summary>
public class StreetLampTests
{
    private static readonly BuiltCity City = new();

    private static IEnumerable<(int X, int Z)> LampsIn(int minX, int minZ, int maxX, int maxZ)
    {
        for (int z = minZ; z < maxZ; z++)
        for (int x = minX; x < maxX; x++)
            if (StreetLamps.At(x, z))
                yield return (x, z);
    }

    [Fact]
    public void ALampStandsOnTheSidewalkNextToTheLotsAndNeverOnTheRoad()
    {
        List<(int X, int Z)> lamps = LampsIn(-300, -300, 300, 300).ToList();
        Assert.True(lamps.Count > 200, $"{lamps.Count} lamps");

        foreach ((int x, int z) in lamps)
        {
            Assert.Equal(Pavement.Sidewalk, CityGrid.PavementAt(x, z));

            // One neighbour is a lot, and none is the corner of another street
            bool besideALot = CityGrid.PavementAt(x - 1, z) == Pavement.None || CityGrid.PavementAt(x + 1, z) == Pavement.None ||
                              CityGrid.PavementAt(x, z - 1) == Pavement.None || CityGrid.PavementAt(x, z + 1) == Pavement.None;
            Assert.True(besideALot, $"the lamp at {x},{z} stands in the middle of the sidewalk");
        }
    }

    [Fact]
    public void LampsStandASpacingApartDownBothSidesOfAStreet()
    {
        // The street on grid line 1, running north to south, along one block
        int line = CityGrid.LineX(1);
        CityBlock block = CityGrid.Block(1, 0);

        foreach (int side in new[] { line - CityGrid.HalfWidth(true, 1), line + CityGrid.HalfWidth(true, 1) - 1 })
        {
            List<int> along = LampsIn(side, block.MinZ, side + 1, block.MaxZ).Select(lamp => lamp.Z).ToList();

            Assert.InRange(along.Count, 3, 5);
            for (int i = 1; i < along.Count; i++) Assert.Equal(StreetLamps.Spacing, along[i] - along[i - 1]);
        }
    }

    [Fact]
    public void TheGeneratorBuildsAPostWithALampOnIt()
    {
        List<(int X, int Z)> lamps = LampsIn(-64, -64, 64, 64).ToList();
        Assert.NotEmpty(lamps);

        foreach ((int x, int z) in lamps)
        {
            int ground = CityTerrain.CityLevel;

            for (int y = ground; y < ground + StreetLamps.PostHeight; y++)
                Assert.Equal(City.Materials.Steel, City.At(x, y, z));

            Assert.Equal(City.Materials.Lamp, City.At(x, ground + StreetLamps.PostHeight, z));
            Assert.Equal(BlockRegistry.Air, City.At(x, ground + StreetLamps.PostHeight + 1, z));
        }
    }

    [Fact]
    public void NobodyStartsAndNothingGrowsInALampPost()
    {
        var plants = new List<Plant>();
        CityPlants.Collect(City.Generator, -300, -300, 300, 300, plants);
        var trunks = plants.Select(plant => (plant.X, plant.Z)).ToHashSet();

        // Where the hills come down into the grid there is no street, and no lamp is built
        foreach ((int x, int z) in LampsIn(-300, -300, 300, 300).Where(lamp => CityTerrain.IsPlain(lamp.X, lamp.Z)))
        {
            Assert.Equal(Ground.Built, City.Generator.Inspect(x, z).Ground);
            Assert.DoesNotContain((x, z), trunks);
        }
    }
}

/// <summary>
/// The big wheel: one body that turns and twelve that go round with it. The game moves them
/// by hand each frame, and whoever stands in a gondola with them.
/// </summary>
public class FerrisWheelTests
{
    private const float Frame = 1f / 60f;

    private sealed class Bodies : IBodyHost
    {
        public List<VoxelBody> All { get; } = new();

        public VoxelWorld World => throw new InvalidOperationException("Nothing here needs a world");
        IReadOnlyList<VoxelBody> IBodyHost.Bodies => All;
        public void AddBody(VoxelBody body) => All.Add(body);
        public void RemoveBody(VoxelBody body) => All.Remove(body);
        public void WithdrawBody(VoxelBody body) => All.Remove(body);
    }

    private static readonly CityGenerator City = new();
    private static readonly Pier Pier = City.Landmark<Pier>();

    private static FerrisWheel Build(out Bodies host)
    {
        host = new Bodies();
        return new FerrisWheel(host, Pier.Hub, City.Materials);
    }

    private static void Turn(FerrisWheel wheel, float seconds)
    {
        for (int frame = 0; frame < seconds / Frame; frame++) wheel.Update(Frame, Vector3.Zero);
    }

    [Fact]
    public void TheGondolasGoRoundWithTheWheelAndHangUnderTheirPivots()
    {
        FerrisWheel wheel = Build(out Bodies host);
        Assert.Equal(1 + FerrisWheel.Gondolas, host.All.Count);

        Vector3[] before = Enumerable.Range(0, FerrisWheel.Gondolas).Select(wheel.PivotOf).ToArray();
        float spinBefore = wheel.Wheel.Spin;

        Turn(wheel, FerrisWheel.TurnSeconds / 4f);

        for (int i = 0; i < FerrisWheel.Gondolas; i++)
        {
            Vector3 pivot = wheel.PivotOf(i);

            // On the rim, in the wheel's plane, a quarter of the way round
            Assert.Equal(FerrisWheel.Radius, Vector3.Distance(pivot, Pier.Hub), 2);
            Assert.Equal(Pier.Hub.Z, pivot.Z, 3);
            Assert.Equal(0f, Vector3.Dot(pivot - Pier.Hub, before[i] - Pier.Hub), 0);

            // Straight under its pivot and upright
            Vector3 cabin = wheel.Cabins[i].Position;
            Assert.Equal(pivot.X, cabin.X, 3);
            Assert.Equal(pivot.Z, cabin.Z, 3);
            Assert.True(cabin.Y < pivot.Y - 1f);
            Assert.Equal(Quaternion.Identity, wheel.Cabins[i].Orientation);
        }

        // The wheel has turned as far as its gondolas have gone
        float turned = (wheel.Wheel.Spin - spinBefore + MathF.Tau) % MathF.Tau;
        Assert.Equal(MathF.PI / 2f, turned, 2);
    }

    /// <summary>The spokes of the body point at the gondolas: the wheel is drawn turned the same way the pivots are counted</summary>
    [Fact]
    public void TheWheelTurnsTheWayItsGondolasGo()
    {
        FerrisWheel wheel = Build(out _);
        Turn(wheel, 7f);

        for (int i = 0; i < FerrisWheel.Gondolas; i++)
        {
            // A point of the rim, in the wheel's own grid, where gondola i hangs
            float angle = i * MathF.Tau / FerrisWheel.Gondolas;
            var local = new Vector3(32f + MathF.Cos(angle) * FerrisWheel.Radius, 32f, 32f + MathF.Sin(angle) * FerrisWheel.Radius);

            Assert.True(Vector3.Distance(wheel.Wheel.ToWorld(local), wheel.PivotOf(i)) < 0.05f, $"gondola {i} hangs off the rim");
        }
    }

    [Fact]
    public void AfterAFullTurnEverythingIsWhereItWas()
    {
        FerrisWheel wheel = Build(out _);
        Vector3 before = wheel.Cabins[5].Position;

        Turn(wheel, FerrisWheel.TurnSeconds / 2f);
        Assert.True(Vector3.Distance(before, wheel.Cabins[5].Position) > FerrisWheel.Radius);

        Turn(wheel, FerrisWheel.TurnSeconds / 2f);
        Assert.True(Vector3.Distance(before, wheel.Cabins[5].Position) < 0.2f);
    }

    [Fact]
    public void TheLowestGondolaPassesAStepAboveThePlanksAndTheRimOverTheHead()
    {
        FerrisWheel wheel = Build(out _);
        float planks = Pier.DeckRow + 1;
        float lowestFloor = float.MaxValue;

        for (int frame = 0; frame < FerrisWheel.TurnSeconds / Frame; frame++)
        {
            wheel.Update(Frame, Vector3.Zero);
            for (int i = 0; i < FerrisWheel.Gondolas; i++)
                lowestFloor = MathF.Min(lowestFloor, wheel.PivotOf(i).Y - FerrisWheel.FloorUnderPivot);
        }

        // Low enough to step in without a jump, and never into the planks
        Assert.InRange(lowestFloor - planks, 0.2f, 0.5f);
        Assert.True(Pier.Hub.Y - FerrisWheel.Radius - 1f > planks + 1.8f);
    }

    [Fact]
    public void WhoeverStandsInAGondolaGoesRoundWithIt()
    {
        FerrisWheel wheel = Build(out _);

        // On the floor of gondola 3, a little off its middle
        float floor = wheel.PivotOf(3).Y - FerrisWheel.FloorUnderPivot - wheel.Cabins[3].Position.Y;
        var offset = new Vector3(0.4f, floor, -0.3f);
        Vector3 rider = wheel.Cabins[3].Position + offset;
        Assert.Equal(3, wheel.CabinOf(rider));

        float highest = rider.Y;
        for (int frame = 0; frame < FerrisWheel.TurnSeconds / Frame; frame++)
        {
            rider = wheel.Update(Frame, rider);
            highest = MathF.Max(highest, rider.Y);

            Assert.True(Vector3.Distance(rider, wheel.Cabins[3].Position + offset) < 0.01f, $"the rider fell behind in frame {frame}");
        }

        Assert.True(highest > Pier.Hub.Y + FerrisWheel.Radius - FerrisWheel.FloorUnderPivot - 0.5f);
    }

    [Fact]
    public void WhoeverStandsBesideTheWheelStaysWhereTheyAre()
    {
        FerrisWheel wheel = Build(out _);
        var bystander = new Vector3(Pier.Hub.X, Pier.DeckRow + 1, Pier.Hub.Z + 6f);

        for (int frame = 0; frame < 20f / Frame; frame++)
            Assert.Equal(bystander, wheel.Update(Frame, bystander));

        Assert.Equal(-1, wheel.CabinOf(bystander));
    }

    /// <summary>Being in a gondola is standing between its floor and its roof, not anywhere under or over it</summary>
    [Fact]
    public void UnderAGondolaOrOnItsRoofIsNotInIt()
    {
        FerrisWheel wheel = Build(out _);

        for (int i = 0; i < FerrisWheel.Gondolas; i++)
        {
            Vector3 floor = wheel.PivotOf(i) - Vector3.UnitY * FerrisWheel.FloorUnderPivot;

            Assert.Equal(i, wheel.CabinOf(floor));
            Assert.Equal(i, wheel.CabinOf(floor + new Vector3(0.9f, 0.3f, -0.9f)));
            Assert.Equal(-1, wheel.CabinOf(floor - Vector3.UnitY * 3f));
            Assert.Equal(-1, wheel.CabinOf(floor + Vector3.UnitY * 2.6f));
            Assert.Equal(-1, wheel.CabinOf(floor + Vector3.UnitX * 2f));
            Assert.Equal(-1, wheel.CabinOf(floor + Vector3.UnitZ * 2f));
        }
    }

    /// <summary>Standing on the planks where the gondolas come by: the next one takes them along, feet on its floor</summary>
    [Fact]
    public void AGondolaPicksUpWhoeverStandsInItsWay()
    {
        FerrisWheel wheel = Build(out _);
        var rider = new Vector3(Pier.Hub.X, Pier.DeckRow + 1, Pier.Hub.Z);

        float waited = 0f;
        while (wheel.CabinOf(rider) < 0 && waited < 10f)
        {
            rider = wheel.Update(Frame, rider);
            waited += Frame;
        }

        // A gondola comes by every four seconds
        Assert.True(waited < FerrisWheel.TurnSeconds / FerrisWheel.Gondolas + 1f, $"waited {waited:0.0} s");

        int cabin = wheel.CabinOf(rider);
        for (int frame = 0; frame < 10f / Frame; frame++) rider = wheel.Update(Frame, rider);

        Assert.Equal(cabin, wheel.CabinOf(rider));
        Assert.True(rider.Y > Pier.DeckRow + 4f, $"after ten seconds the rider is at row {rider.Y:0.0}");
        Assert.True(rider.Y >= wheel.PivotOf(cabin).Y - FerrisWheel.FloorUnderPivot - 0.001f);
    }

    /// <summary>The cabins hang between the wheel's two rims: nothing of the wheel goes through one on its way round</summary>
    [Fact]
    public void NoCabinIsInTheWayOfTheWheel()
    {
        FerrisWheel wheel = Build(out _);

        for (int step = 0; step < 48; step++)
        {
            Turn(wheel, 0.5f);

            foreach (VoxelBody cabin in wheel.Cabins)
            {
                // The cabin from its floor to its roof, without the rod it hangs by
                var box = new Raylib_cs.BoundingBox(cabin.Position + new Vector3(-1.25f, -2f, -1.25f), cabin.Position + new Vector3(1.25f, 0.75f, 1.25f));
                Assert.False(wheel.Wheel.OverlapsBox(box), $"the wheel goes through a cabin after {step * 0.5f} s");
            }
        }
    }

    /// <summary>The frames on the pier hold the axle, and the wheel turns between them without touching them</summary>
    [Fact]
    public void TheWheelTurnsBetweenItsFramesOnThePier()
    {
        var built = new BuiltCity();
        FerrisWheel wheel = Build(out _);

        int hubX = (int)MathF.Floor(Pier.Hub.X);
        int hubY = (int)MathF.Floor(Pier.Hub.Y);
        int hubZ = (int)MathF.Floor(Pier.Hub.Z);

        // A leg of each frame on the planks, and the axle's end up at the hub
        Assert.Equal(built.Materials.Steel, built.At(hubX + 10, Pier.DeckRow + 1, hubZ + 4));
        Assert.Equal(built.Materials.Steel, built.At(hubX - 10, Pier.DeckRow + 1, hubZ - 4));
        Assert.Equal(built.Materials.Steel, built.At(hubX, hubY, hubZ + 3));

        for (int y = Pier.DeckRow + 1; y <= hubY + 1; y++)
        for (int x = hubX - 12; x <= hubX + 12; x++)
        foreach (int z in new[] { hubZ - 4, hubZ + 4 })
        {
            if (!built.Solid(x, y, z)) continue;

            var block = new Raylib_cs.BoundingBox(new Vector3(x, y, z), new Vector3(x + 1, y + 1, z + 1));
            Assert.False(wheel.Wheel.OverlapsBox(block), $"the wheel scrapes its frame at {x},{y},{z}");
        }
    }
}
