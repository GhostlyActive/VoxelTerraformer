using VoxelEngine.MathTools;
using VoxelEngine.World;

namespace Games.InstantCamera;

internal enum PlantKind : byte
{
    /// <summary>The tall, thin fan palm that lines the boulevards</summary>
    TallPalm,

    /// <summary>A shorter palm with a fuller crown, for yards and the beach</summary>
    Palm,
    Oak,
    Pine,
    Shrub,
}

/// <summary>A plant standing on the ground at (X, Y, Z); Y is the first free row above the ground</summary>
internal readonly record struct Plant(PlantKind Kind, int X, int Y, int Z, int Height, float Radius, byte Leaves)
{
    /// <summary>Is a player standing at this column inside the trunk or under the lowest leaves?</summary>
    public bool Blocks(float x, float z)
    {
        float dx = x - (X + 0.5f);
        float dz = z - (Z + 0.5f);
        float reach = Kind is PlantKind.Oak or PlantKind.Pine ? Radius + 0.6f : 1.3f;
        return dx * dx + dz * dz < reach * reach;
    }
}

/// <summary>
/// Where the city's plants grow and what they look like: palms along every boulevard, palms and
/// oaks in yards, parks and plazas, palms on the beach, and on the hills and mountains a forest
/// of oaks below and pines above, in patches with open ground between them, up to the tree line.
/// Each plant is decided by its own cell of a scattering grid, so a chunk finds every plant that
/// reaches into it by looking at the cells around it.
/// </summary>
internal static class CityPlants
{
    /// <summary>The furthest any plant reaches from its trunk, in blocks</summary>
    public const int Reach = 5;

    private const int Cell = 8;
    private const int BoulevardSpacing = 16;
    private const int Seed = 913;

    /// <summary>Every plant whose trunk stands inside the area</summary>
    public static void Collect(CityGenerator city, int minX, int minZ, int maxX, int maxZ, List<Plant> plants)
    {
        CollectBoulevardPalms(city, minX, minZ, maxX, maxZ, plants);

        for (int cellZ = CityGrid.FloorDiv(minZ, Cell); cellZ <= CityGrid.FloorDiv(maxZ - 1, Cell); cellZ++)
        for (int cellX = CityGrid.FloorDiv(minX, Cell); cellX <= CityGrid.FloorDiv(maxX - 1, Cell); cellX++)
        {
            uint seed = CityHash.Mix(cellX, cellZ, Seed);
            int x = cellX * Cell + 1 + (int)(CityHash.Unit(seed, 0) * (Cell - 2));
            int z = cellZ * Cell + 1 + (int)(CityHash.Unit(seed, 1) * (Cell - 2));
            if (x < minX || x >= maxX || z < minZ || z >= maxZ) continue;

            if (Grow(city, x, z, seed) is { } plant) plants.Add(plant);
        }
    }

    /// <summary>The plant of one scattering cell, decided by the ground its point falls on</summary>
    private static Plant? Grow(CityGenerator city, int x, int z, uint seed)
    {
        Spot spot = city.Inspect(x, z);
        float roll = CityHash.Unit(seed, 2);

        switch (spot.Ground)
        {
            case Ground.Wild:
                return Wild(x, z, spot, roll, seed);

            case Ground.Beach:
                return roll < 0.03f ? Palm(x, spot.Y, z, seed, tall: false) : null;

            case Ground.Plaza:
                return roll < 0.25f && Clear(city, x, z, 3) ? Palm(x, spot.Y, z, seed, tall: true) : null;

            case Ground.FrontYard:
                if (!Clear(city, x, z, 2)) return null;
                return roll < 0.3f ? Palm(x, spot.Y, z, seed, tall: CityHash.Unit(seed, 3) < 0.6f) : roll < 0.4f ? Oak(x, spot.Y, z, seed, small: true) : null;

            case Ground.BackYard:
                if (!Clear(city, x, z, 3)) return null;
                return roll < 0.3f ? Oak(x, spot.Y, z, seed, small: true) : roll < 0.42f ? Palm(x, spot.Y, z, seed, tall: false) : null;

            case Ground.Lawn:
                if (!Clear(city, x, z, 2)) return null;
                return roll < 0.45f ? Oak(x, spot.Y, z, seed, small: false) : roll < 0.7f ? Palm(x, spot.Y, z, seed, tall: CityHash.Unit(seed, 3) < 0.5f) : null;

            default:
                return null;
        }
    }

    /// <summary>
    /// Forest on the hills and mountains: oaks low down, pines higher up, in patches with open
    /// ground and scrub between them, thinning out towards the tree line and at the very foot of
    /// the hills, where they meet the city.
    /// </summary>
    private static Plant? Wild(int x, int z, Spot spot, float roll, uint seed)
    {
        int ground = spot.Y;
        if (ground > CityTerrain.TreeLine) return null;

        // No relief: the slope between the city and the beach, planted with palms like the
        // parks along the bluffs
        if (spot.Land.Relief < 1f)
            return roll < 0.07f ? Palm(x, ground, z, seed, tall: CityHash.Unit(seed, 3) < 0.7f) : null;

        float patches = Noise.Fbm2D(x * 0.008f, z * 0.008f, Seed + 31, 3, 0.5f, 2f);
        float forest =
            Noise.SmoothStep(0.30f, 0.50f, patches) *
            (1f - Noise.SmoothStep(CityTerrain.TreeLine - 36f, CityTerrain.TreeLine, ground)) *
            Noise.SmoothStep(1f, 8f, spot.Land.Relief);

        if (roll < forest * 0.92f)
        {
            bool pine = ground > 100 || (ground > 66 && CityHash.Unit(seed, 3) < (ground - 66) / 34f);
            return pine ? Pine(x, ground, z, seed) : Oak(x, ground, z, seed, small: false);
        }

        return roll < forest * 0.92f + 0.3f && ground < 150 ? new Plant(PlantKind.Shrub, x, ground, z, 1, 1.3f, 0) : null;
    }

    /// <summary>Is the ground around a point open, so a crown does not grow into a wall or over a pool?</summary>
    private static bool Clear(CityGenerator city, int x, int z, int distance)
        => IsOpen(city.Inspect(x - distance, z).Ground) && IsOpen(city.Inspect(x + distance, z).Ground) &&
           IsOpen(city.Inspect(x, z - distance).Ground) && IsOpen(city.Inspect(x, z + distance).Ground);

    private static bool IsOpen(Ground ground)
        => ground is Ground.Lawn or Ground.FrontYard or Ground.BackYard or Ground.Plaza or Ground.Sidewalk or Ground.Path;

    /// <summary>Tall palms every few metres down both sidewalks of every boulevard</summary>
    private static void CollectBoulevardPalms(CityGenerator city, int minX, int minZ, int maxX, int maxZ, List<Plant> plants)
    {
        for (int index = CityGrid.FloorDiv(minX, CityGrid.PitchX) - 1; index <= CityGrid.FloorDiv(maxX, CityGrid.PitchX) + 2; index++)
        {
            if (!CityGrid.IsBoulevard(true, index)) continue;

            int line = CityGrid.LineX(index);
            int road = CityGrid.RoadHalf(true, index);

            for (int z = CityGrid.FloorDiv(minZ, BoulevardSpacing) * BoulevardSpacing + BoulevardSpacing / 2; z < maxZ; z += BoulevardSpacing)
            {
                TryStreetPalm(city, line + road + 1, z, 0, 1, minX, minZ, maxX, maxZ, plants);
                TryStreetPalm(city, line - road - 2, z, 0, 1, minX, minZ, maxX, maxZ, plants);
            }
        }

        for (int index = CityGrid.FloorDiv(minZ, CityGrid.PitchZ) - 1; index <= CityGrid.FloorDiv(maxZ, CityGrid.PitchZ) + 2; index++)
        {
            if (!CityGrid.IsBoulevard(false, index)) continue;

            int line = CityGrid.LineZ(index);
            int road = CityGrid.RoadHalf(false, index);

            for (int x = CityGrid.FloorDiv(minX, BoulevardSpacing) * BoulevardSpacing + BoulevardSpacing / 2; x < maxX; x += BoulevardSpacing)
            {
                TryStreetPalm(city, x, line + road + 1, 1, 0, minX, minZ, maxX, maxZ, plants);
                TryStreetPalm(city, x, line - road - 2, 1, 0, minX, minZ, maxX, maxZ, plants);
            }
        }
    }

    /// <summary>
    /// A palm on a sidewalk, unless the spot is out of the area or too close to a corner: the
    /// sidewalk has to carry on four blocks to either side along the street, which keeps the
    /// palms off the crossings, out of the intersections and off ground that is not city
    /// </summary>
    private static void TryStreetPalm(CityGenerator city, int x, int z, int alongX, int alongZ,
        int minX, int minZ, int maxX, int maxZ, List<Plant> plants)
    {
        if (x < minX || x >= maxX || z < minZ || z >= maxZ) return;

        for (int step = -4; step <= 4; step += 4)
            if (city.Inspect(x + alongX * step, z + alongZ * step).Ground != Ground.Sidewalk) return;

        plants.Add(Palm(x, CityTerrain.CityLevel, z, CityHash.Mix(x, z, Seed + 7), tall: true));
    }

    private static Plant Palm(int x, int y, int z, uint seed, bool tall) => tall
        ? new Plant(PlantKind.TallPalm, x, y, z, CityHash.Range(seed, 4, 13, 20), 3f, 0)
        : new Plant(PlantKind.Palm, x, y, z, CityHash.Range(seed, 4, 5, 9), 4f, 0);

    private static Plant Oak(int x, int y, int z, uint seed, bool small)
    {
        float radius = (small ? 2.2f : 2.8f) + CityHash.Unit(seed, 5) * 1.1f;
        return new Plant(PlantKind.Oak, x, y, z, CityHash.Range(seed, 6, 3, 5), radius, (byte)(CityHash.Unit(seed, 7) < 0.5f ? 0 : 1));
    }

    private static Plant Pine(int x, int y, int z, uint seed)
        => new(PlantKind.Pine, x, y, z, CityHash.Range(seed, 8, 9, 16), 2.4f + CityHash.Unit(seed, 9) * 1.0f, 0);

    /// <summary>Writes the part of a plant that lies inside the chunk; leaves and trunks only go into air</summary>
    public static void Stamp(in Plant plant, ChunkCoord coord, byte[] blocks, int worldHeight, CityMaterials materials)
    {
        var target = new PlantTarget(coord, blocks, worldHeight);

        switch (plant.Kind)
        {
            case PlantKind.TallPalm:
            case PlantKind.Palm:
                StampPalm(plant, target, materials);
                break;
            case PlantKind.Oak:
                target.Fill(plant.X, plant.Y, plant.Y + plant.Height, plant.Z, materials.Bark);
                StampBlob(plant, target, plant.Y + plant.Height + plant.Radius * 0.55f, plant.Radius, plant.Radius * 0.8f, materials.Leaves[plant.Leaves]);
                break;
            case PlantKind.Pine:
                StampPine(plant, target, materials);
                break;
            case PlantKind.Shrub:
                StampBlob(plant, target, plant.Y + 0.2f, plant.Radius, 1f, materials.Shrub);
                break;
        }
    }

    /// <summary>A trunk with a crown of eight fronds that reach out and droop at their tips</summary>
    private static void StampPalm(in Plant plant, PlantTarget target, CityMaterials materials)
    {
        target.Fill(plant.X, plant.Y, plant.Y + plant.Height, plant.Z, materials.PalmTrunk);

        int top = plant.Y + plant.Height;
        target.Set(plant.X, top, plant.Z, materials.PalmLeaves);
        target.Set(plant.X, top + 1, plant.Z, materials.PalmLeaves);

        int length = plant.Kind == PlantKind.TallPalm ? 3 : 4;

        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dz == 0) continue;

            bool diagonal = dx != 0 && dz != 0;
            int steps = diagonal ? length - 1 : length;

            for (int step = 1; step <= steps; step++)
            {
                int droop = Math.Max(0, step - (diagonal ? 1 : 2));
                target.Set(plant.X + dx * step, top - droop, plant.Z + dz * step, materials.PalmLeaves);
            }
        }
    }

    /// <summary>A cone of needles in tiers, wider every third row, around a trunk</summary>
    private static void StampPine(in Plant plant, PlantTarget target, CityMaterials materials)
    {
        target.Fill(plant.X, plant.Y, plant.Y + plant.Height, plant.Z, materials.Bark);

        int bottom = plant.Y + 2;
        int top = plant.Y + plant.Height + 2;
        int reach = (int)MathF.Ceiling(plant.Radius + 0.6f);

        for (int y = bottom; y < top; y++)
        {
            float rise = (y - bottom) / (float)(top - bottom);
            float radius = plant.Radius * (1f - rise) + ((y - plant.Y) % 3 == 0 ? 0.6f : 0f);

            for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
                if (dx * dx + dz * dz <= radius * radius)
                    target.Set(plant.X + dx, y, plant.Z + dz, materials.Needles);
        }

        target.Set(plant.X, top, plant.Z, materials.Needles);
    }

    /// <summary>An ellipsoid of leaves around (X, centreY, Z)</summary>
    private static void StampBlob(in Plant plant, PlantTarget target, float centreY, float radius, float radiusY, byte leaves)
    {
        int reach = (int)MathF.Ceiling(radius);
        int reachY = (int)MathF.Ceiling(radiusY);
        int middleY = (int)MathF.Floor(centreY);

        for (int y = middleY - reachY; y <= middleY + reachY; y++)
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            float u = dx / radius;
            float v = (y + 0.5f - centreY) / radiusY;
            float w = dz / radius;
            if (u * u + v * v + w * w <= 1f) target.Set(plant.X + dx, y, plant.Z + dz, leaves);
        }
    }

    /// <summary>The chunk a plant is written into, in world coordinates</summary>
    private readonly struct PlantTarget
    {
        private readonly byte[] _blocks;
        private readonly int _originX;
        private readonly int _originZ;
        private readonly int _height;

        public PlantTarget(ChunkCoord coord, byte[] blocks, int height)
        {
            _blocks = blocks;
            _originX = coord.X * Chunk.Size;
            _originZ = coord.Z * Chunk.Size;
            _height = height;
        }

        public void Set(int x, int y, int z, byte id)
        {
            int localX = x - _originX;
            int localZ = z - _originZ;
            if ((uint)localX >= Chunk.Size || (uint)localZ >= Chunk.Size || (uint)y >= (uint)_height) return;

            int index = Chunk.Index(localX, y, localZ);
            if (_blocks[index] == BlockRegistry.Air) _blocks[index] = id;
        }

        public void Fill(int x, int from, int to, int z, byte id)
        {
            for (int y = from; y < to; y++) Set(x, y, z, id);
        }
    }
}
