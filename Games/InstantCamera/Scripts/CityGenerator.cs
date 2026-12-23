using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>What lies on the surface of a column, for plants and for finding a place to start</summary>
internal enum Ground : byte
{
    Sea,
    Beach,

    /// <summary>Hills and mountains: the land as it is, outside the city</summary>
    Wild,
    Road,
    Sidewalk,

    /// <summary>The paved ground around the towers</summary>
    Plaza,

    /// <summary>Open grass: a park, the sculpture garden, a lot too steep or too close to the sea to build on</summary>
    Lawn,
    FrontYard,
    BackYard,
    Parking,
    Path,
    Water,

    /// <summary>A building stands here</summary>
    Built,
}

/// <summary>A column's surface, its first free row and the land under it</summary>
internal readonly record struct Spot(Ground Ground, int Y, LandSample Land);

/// <summary>A place to start the game: where the feet go, and what part of the city that is</summary>
public readonly record struct CityStart(Vector3 Feet, string Place)
{
    /// <summary>What the player looks at when they arrive; null where the longest open view will do</summary>
    public Vector3? LookAt { get; init; }
}

/// <summary>
/// A city to photograph, loosely after Los Angeles: a grid of long blocks on a flat basin, towers
/// downtown and a smaller cluster on the Westside, houses with lawns, palms and pools, shops on
/// the boulevards, parks, a beach along the ocean, and wooded hills and snowy mountains around
/// it all. Every column is worked out from its own coordinates, so the chunks come out of the
/// worker threads in any order and still meet seamlessly.
/// </summary>
public sealed class CityGenerator : ITerrainGenerator
{
    private const int GardenPathInner = 27;
    private const int GardenPathOuter = 30;

    private readonly CityMaterials _materials;
    private readonly SculptureGarden _garden;
    private readonly Landmark[] _landmarks;

    internal CityMaterials Materials => _materials;

    /// <summary>What stands at fixed places in the world, on top of what the land and the street grid make</summary>
    internal IReadOnlyList<Landmark> Landmarks => _landmarks;

    public CityGenerator()
    {
        _materials = CityMaterials.Register();

        CityBlock gardenBlock = CityGrid.Block(CityPlan.GardenBlockX, CityPlan.GardenBlockZ);
        _garden = new SculptureGarden(_materials.Gallery, gardenBlock.Centre, CityTerrain.CityLevel);

        var landmarks = new List<Landmark>
        {
            new HillsideSign(_materials),
            new Observatory(_materials),
            new Pier(_materials),
            new FilmStudio(_materials),
            new Stadium(_materials),
            new Harbour(_materials),
            new River(_materials),
        };

        // Over all of it, the river included, whose bed its pillars keep out of
        landmarks.Add(new Freeway(_materials, landmarks[^1].Bounds));

        // The small things last, and only where none of the big ones stands
        Landmark[] big = landmarks.ToArray();
        landmarks.AddRange(LifeguardTower.Along(_materials, (x, z) => big.Any(landmark => landmark.Covers(x, z))));
        landmarks.AddRange(OilPump.OfTheField(_materials));

        _landmarks = landmarks.ToArray();
    }

    /// <summary>The one landmark of a kind, for whoever has to hang something on it</summary>
    internal T Landmark<T>() where T : Landmark => _landmarks.OfType<T>().Single();

    public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
    {
        int originX = coord.X * Chunk.Size;
        int originZ = coord.Z * Chunk.Size;
        var plain = new PlainAreas();

        for (int z = 0; z < Chunk.Size; z++)
        for (int x = 0; x < Chunk.Size; x++)
            FillColumn(originX + x, originZ + z, new ColumnWriter(blocks, x, z, worldHeight), plain);

        var plants = new List<Plant>();
        CityPlants.Collect(this,
            originX - CityPlants.Reach, originZ - CityPlants.Reach,
            originX + Chunk.Size + CityPlants.Reach, originZ + Chunk.Size + CityPlants.Reach,
            plants);

        foreach (Plant plant in plants)
            CityPlants.Stamp(plant, coord, blocks, worldHeight, _materials);

        _garden.Stamp(coord, blocks, worldHeight);

        foreach (Landmark landmark in _landmarks)
            landmark.Stamp(coord, blocks, worldHeight);
    }

    /// <inheritdoc cref="CitySpawn.Pick"/>
    public CityStart PickStart(Random random) => CitySpawn.Pick(this, random);

    private void FillColumn(int x, int z, ColumnWriter column, PlainAreas plain)
    {
        CityMaterials materials = _materials;
        LandSample land = CityTerrain.Sample(x, z);

        if (land.IsSea)
        {
            column.Fill(0, land.Ground - 3, BlockRegistry.Stone);
            column.Fill(land.Ground - 3, land.Ground, materials.Sand);
            column.Fill(land.Ground, CityTerrain.SeaLevel, materials.Sea);
            return;
        }

        if (land.IsBeach)
        {
            column.Fill(0, land.Ground - 4, BlockRegistry.Stone);
            column.Fill(land.Ground - 4, land.Ground, materials.Sand);
            return;
        }

        if (!land.IsPlain)
        {
            // The engine's own terrain block, coloured by height: grass, forest green, rock,
            // scree and the snow on the peaks
            column.Fill(0, land.Ground - 5, BlockRegistry.Stone);
            column.Fill(land.Ground - 5, land.Ground, BlockRegistry.Terrain);
            return;
        }

        int ground = CityTerrain.CityLevel;
        column.Fill(0, ground - 4, BlockRegistry.Stone);
        column.Fill(ground - 4, ground - 1, materials.Soil);

        Pavement pavement = CityGrid.PavementAt(x, z);
        if (pavement != Pavement.None)
        {
            column.Set(ground - 1, pavement == Pavement.Sidewalk && WalkOfStars.At(x, z, materials) is { } star ? star : PavementBlock(pavement));

            if (pavement == Pavement.Sidewalk && StreetLamps.At(x, z))
            {
                column.Fill(ground, ground + StreetLamps.PostHeight, materials.Steel);
                column.Set(ground + StreetLamps.PostHeight, materials.Lamp);
            }

            return;
        }

        CityBlock block = CityGrid.BlockAt(x, z);
        switch (CityPlan.KindOf(block))
        {
            case BlockKind.Towers:
            {
                column.Set(ground - 1, materials.Concrete);
                if (TowerAt(block, x, z, plain) is { } tower) tower.Fill(x, z, column, materials);
                break;
            }

            case BlockKind.Sight:
                column.Set(ground - 1, materials.Concrete);
                break;

            case BlockKind.Houses:
            {
                Lot lot = CityPlan.LotAt(block, x, z);
                if (!plain.IsPlain(lot.MinX, lot.MinZ, lot.MaxX, lot.MaxZ)) column.Set(ground - 1, materials.Lawn);
                else if (lot.Shop) Shop.Plan(lot, materials).Fill(lot, x, z, column, materials);
                else House.Plan(lot, materials).Fill(lot, x, z, column, materials);
                break;
            }

            default:
            {
                Ground surface = OpenGround(block, x, z);
                if (surface == Ground.Water)
                {
                    column.Set(ground - 3, materials.Soil);
                    column.Fill(ground - 2, ground, materials.Sea);
                }
                else
                {
                    column.Set(ground - 1, surface == Ground.Path ? materials.Concrete : materials.Lawn);
                }

                break;
            }
        }
    }

    private byte PavementBlock(Pavement pavement) => pavement switch
    {
        Pavement.Sidewalk => _materials.Sidewalk,
        Pavement.CentreLine => _materials.CentreLine,
        Pavement.LaneLine or Pavement.Crossing => _materials.RoadPaint,
        _ => _materials.Asphalt,
    };

    /// <summary>The tower of the parcel a column lies in, if the parcel has one and stands on flat ground</summary>
    private Tower? TowerAt(in CityBlock block, int x, int z, PlainAreas? plain)
    {
        Parcel parcel = CityPlan.ParcelAt(block, x, z);
        bool flat = plain?.IsPlain(parcel.MinX, parcel.MinZ, parcel.MaxX, parcel.MaxZ)
                    ?? CityTerrain.IsPlainArea(parcel.MinX, parcel.MinZ, parcel.MaxX, parcel.MaxZ);
        if (!flat) return null;

        var centre = new Vector2((parcel.MinX + parcel.MaxX) * 0.5f, (parcel.MinZ + parcel.MaxZ) * 0.5f);
        return Tower.Plan(parcel, CityPlan.Towerness(centre), _materials);
    }

    /// <summary>
    /// The ground of a park or the sculpture garden: lawn crossed by two paths, a pond in some
    /// parks, and in the garden a ring path around the plinths.
    /// </summary>
    private static Ground OpenGround(in CityBlock block, int x, int z)
    {
        Vector2 centre = block.Centre;
        float dx = x + 0.5f - centre.X;
        float dz = z + 0.5f - centre.Y;

        if (CityPlan.KindOf(block) == BlockKind.Garden)
        {
            float distance = MathF.Sqrt(dx * dx + dz * dz);
            return distance is >= GardenPathInner and < GardenPathOuter ? Ground.Path : Ground.Lawn;
        }

        if (MathF.Abs(dx) < 1.5f || MathF.Abs(dz) < 1.5f) return Ground.Path;

        uint seed = CityHash.Mix(block.X, block.Z, 23);
        if (CityHash.Unit(seed, 0) < 0.6f)
        {
            // A pond in one quarter of the park
            float pondX = centre.X + (CityHash.Unit(seed, 1) < 0.5f ? -1f : 1f) * block.Width * 0.25f;
            float pondZ = centre.Y + (CityHash.Unit(seed, 2) < 0.5f ? -1f : 1f) * block.Length * 0.25f;
            float u = (x + 0.5f - pondX) / (block.Width * 0.16f);
            float v = (z + 0.5f - pondZ) / (block.Length * 0.12f);
            if (u * u + v * v <= 1f) return Ground.Water;
        }

        return Ground.Lawn;
    }

    /// <summary>What lies on the surface of a column, worked out the same way the column is built</summary>
    internal Spot Inspect(int x, int z)
    {
        LandSample land = CityTerrain.Sample(x, z);

        foreach (Landmark landmark in _landmarks)
            if (landmark.Covers(x, z))
                return new Spot(Ground.Built, land.Ground, land);

        if (land.IsSea) return new Spot(Ground.Sea, CityTerrain.SeaLevel, land);
        if (land.IsBeach) return new Spot(Ground.Beach, land.Ground, land);
        if (!land.IsPlain) return new Spot(Ground.Wild, land.Ground, land);

        int ground = CityTerrain.CityLevel;

        Pavement pavement = CityGrid.PavementAt(x, z);
        if (pavement == Pavement.Sidewalk) return new Spot(StreetLamps.At(x, z) ? Ground.Built : Ground.Sidewalk, ground, land);
        if (pavement != Pavement.None) return new Spot(Ground.Road, ground, land);

        CityBlock block = CityGrid.BlockAt(x, z);
        switch (CityPlan.KindOf(block))
        {
            case BlockKind.Towers:
                return new Spot(TowerAt(block, x, z, null) is { } tower && tower.Covers(x, z) ? Ground.Built : Ground.Plaza, ground, land);

            case BlockKind.Sight:
                return new Spot(Ground.Plaza, ground, land);

            case BlockKind.Houses:
            {
                Lot lot = CityPlan.LotAt(block, x, z);
                if (!CityTerrain.IsPlainArea(lot.MinX, lot.MinZ, lot.MaxX, lot.MaxZ)) return new Spot(Ground.Lawn, ground, land);

                if (lot.Shop)
                    return new Spot(Shop.Plan(lot, _materials).Covers(x, z) ? Ground.Built : Ground.Parking, ground, land);

                House house = House.Plan(lot, _materials);
                if (house.Covers(x, z)) return new Spot(Ground.Built, ground, land);
                if (house.InPool(x, z)) return new Spot(Ground.Water, ground, land);

                bool front = lot.FromFront(x) < lot.FromFront(lot.FrontWest ? house.MinX : house.MaxX - 1);
                return new Spot(front ? Ground.FrontYard : Ground.BackYard, ground, land);
            }

            default:
            {
                Ground surface = OpenGround(block, x, z);

                // The sculptures stand inside the garden's ring path: no plants and no start there
                if (CityPlan.KindOf(block) == BlockKind.Garden &&
                    Vector2.Distance(new Vector2(x + 0.5f, z + 0.5f), _garden.Centre) < GardenPathInner)
                    surface = Ground.Built;

                return new Spot(surface, ground, land);
            }
        }
    }

    /// <summary>
    /// Whether lots and parcels stand on flat ground, remembered for the chunk being generated:
    /// every column of a lot asks, and the answer costs five samples of the land.
    /// </summary>
    private sealed class PlainAreas
    {
        private readonly Dictionary<(int, int, int, int), bool> _known = new();

        public bool IsPlain(int minX, int minZ, int maxX, int maxZ)
        {
            var key = (minX, minZ, maxX, maxZ);
            if (!_known.TryGetValue(key, out bool plain))
            {
                plain = CityTerrain.IsPlainArea(minX, minZ, maxX, maxZ);
                _known[key] = plain;
            }

            return plain;
        }
    }
}
