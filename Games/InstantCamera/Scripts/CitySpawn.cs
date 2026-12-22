using System.Numerics;

namespace Games.InstantCamera;

/// <summary>
/// Picks where a game starts. First a kind of place, weighted so the city, the beach, the hills
/// and the mountains all come up regularly; then random points in the area of that kind until
/// one turns up where the player can stand: open ground, not too steep, no water, no wall and no
/// tree in the way.
/// </summary>
internal static class CitySpawn
{
    private const int Attempts = 3000;

    private enum Area
    {
        Downtown,
        Westside,
        Neighbourhood,
        Boulevard,
        Park,
        Garden,
        Beach,
        Hills,
        Mountains,
        Peak,
    }

    /// <summary>A kind of place, how often it is wished for, and the circle its points are drawn from</summary>
    private readonly record struct Wish(Area Area, float Weight, Vector2 Centre, float Radius, string Name);

    // The whole map worth starting in: the basin, its beaches and the slopes around it
    private static readonly Vector2 MapCentre = new(25f, -50f);
    private const float MapRadius = 1500f;

    /// <summary>The middle of the high range north of the city, as far as the view reaches from the basin</summary>
    private static readonly Vector2 MountainCentre = new(250f, -1150f);

    private static readonly Wish[] Wishes =
    {
        new(Area.Downtown, 0.22f, CityTerrain.Downtown, 300f, "Downtown"),
        new(Area.Westside, 0.08f, CityTerrain.Westside, 190f, "Among the Westside towers"),
        new(Area.Neighbourhood, 0.15f, MapCentre, MapRadius, "In a quiet neighbourhood"),
        new(Area.Boulevard, 0.08f, MapCentre, MapRadius, "On a palm boulevard"),
        new(Area.Park, 0.04f, MapCentre, MapRadius, "In a city park"),
        new(Area.Garden, 0.03f, GardenCentre(), 52f, "In the sculpture garden"),
        new(Area.Beach, 0.14f, MapCentre, MapRadius, "On the beach"),
        new(Area.Hills, 0.13f, new Vector2(-850f, -480f), 650f, "In the wooded hills"),
        new(Area.Mountains, 0.10f, MountainCentre, 800f, "Up in the mountains"),
        new(Area.Peak, 0.03f, MountainCentre, 800f, "On a snowy peak"),
    };

    /// <summary>Of all games, the share that starts at one of the landmarks rather than somewhere in a kind of place</summary>
    private const float AtALandmark = 0.3f;

    /// <summary>A random place to start, and what part of the city it is in</summary>
    public static CityStart Pick(CityGenerator city, Random random)
    {
        if (random.NextSingle() < AtALandmark)
        {
            List<CityStart> sights = city.Landmarks.Select(landmark => landmark.Start).OfType<CityStart>().ToList();
            if (sights.Count > 0) return sights[random.Next(sights.Count)];
        }

        Wish wish = Roll(random);
        CityStart? fallback = null;

        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            // Uniform over the circle: the square root keeps the middle from crowding
            float angle = random.NextSingle() * MathF.Tau;
            float distance = MathF.Sqrt(random.NextSingle()) * wish.Radius;
            int x = (int)MathF.Floor(wish.Centre.X + MathF.Cos(angle) * distance);
            int z = (int)MathF.Floor(wish.Centre.Y + MathF.Sin(angle) * distance);

            if (!TryStand(city, x, z, out Area area, out int ground)) continue;

            var start = new CityStart(new Vector3(x + 0.5f, ground, z + 0.5f), NameOf(area));
            if (area == wish.Area) return start;

            fallback ??= start;
        }

        // Two streets crossing next to downtown: always open, should every draw have missed
        return fallback ?? new CityStart(new Vector3(CityGrid.LineX(0) + 0.5f, CityTerrain.CityLevel, CityGrid.LineZ(0) + 0.5f), NameOf(Area.Downtown));
    }

    private static Wish Roll(Random random)
    {
        float total = 0f;
        foreach (Wish wish in Wishes) total += wish.Weight;

        float roll = random.NextSingle() * total;
        foreach (Wish wish in Wishes)
        {
            roll -= wish.Weight;
            if (roll < 0f) return wish;
        }

        return Wishes[0];
    }

    /// <summary>Can the player stand on this column, and what kind of place is it?</summary>
    private static bool TryStand(CityGenerator city, int x, int z, out Area area, out int ground)
    {
        Spot spot = city.Inspect(x, z);
        area = default;
        ground = spot.Y;

        switch (spot.Ground)
        {
            case Ground.Sea or Ground.Water or Ground.Built:
                return false;

            case Ground.Wild:
                if (!Walkable(x, z, ground) || !Lookout(x, z, ground)) return false;
                area = ground > 200 ? Area.Peak : spot.Land.Relief > 100f || ground > 150 ? Area.Mountains : Area.Hills;
                break;

            case Ground.Beach:
                area = Area.Beach;
                break;

            default:
                area = CityArea(x, z, spot.Ground);
                break;
        }

        return !InPlant(city, x, z);
    }

    /// <summary>
    /// Out in the hills a start needs a view: the ground falls away or stays level in most
    /// directions, so the player looks out over the land rather than at the walls of a hollow
    /// </summary>
    private static bool Lookout(int x, int z, int ground)
    {
        const int distance = 18;
        int open = 0;

        for (int i = 0; i < 8; i++)
        {
            float angle = i * MathF.Tau / 8f;
            int sampleX = x + (int)MathF.Round(MathF.Cos(angle) * distance);
            int sampleZ = z + (int)MathF.Round(MathF.Sin(angle) * distance);

            if (CityTerrain.Sample(sampleX, sampleZ).Ground <= ground + 2) open++;
        }

        return open >= 6;
    }

    /// <summary>No cliff: the neighbours on every side are within two rows</summary>
    private static bool Walkable(int x, int z, int ground)
        => Math.Abs(CityTerrain.Sample(x - 1, z).Ground - ground) <= 2 && Math.Abs(CityTerrain.Sample(x + 1, z).Ground - ground) <= 2 &&
           Math.Abs(CityTerrain.Sample(x, z - 1).Ground - ground) <= 2 && Math.Abs(CityTerrain.Sample(x, z + 1).Ground - ground) <= 2;

    private static Area CityArea(int x, int z, Ground ground)
    {
        CityBlock block = CityGrid.BlockAt(x, z);

        switch (CityPlan.KindOf(block))
        {
            case BlockKind.Towers:
                return CityPlan.IsDowntown(block.Centre) ? Area.Downtown : Area.Westside;
            case BlockKind.Garden:
                return Area.Garden;
            case BlockKind.Park:
                return Area.Park;
        }

        if (ground == Ground.Parking) return Area.Boulevard;

        // On the street: a boulevard runs past this side of the block
        bool boulevard =
            (x < block.MinX && CityGrid.IsBoulevard(true, block.X)) || (x >= block.MaxX && CityGrid.IsBoulevard(true, block.X + 1)) ||
            (z < block.MinZ && CityGrid.IsBoulevard(false, block.Z)) || (z >= block.MaxZ && CityGrid.IsBoulevard(false, block.Z + 1));

        return ground is Ground.Road or Ground.Sidewalk && boulevard ? Area.Boulevard : Area.Neighbourhood;
    }

    private static bool InPlant(CityGenerator city, int x, int z)
    {
        var plants = new List<Plant>();
        CityPlants.Collect(city, x - CityPlants.Reach, z - CityPlants.Reach, x + CityPlants.Reach + 1, z + CityPlants.Reach + 1, plants);

        foreach (Plant plant in plants)
            if (plant.Blocks(x + 0.5f, z + 0.5f)) return true;

        return false;
    }

    private static string NameOf(Area area)
    {
        foreach (Wish wish in Wishes)
            if (wish.Area == area) return wish.Name;

        return "";
    }

    private static Vector2 GardenCentre() => CityGrid.Block(CityPlan.GardenBlockX, CityPlan.GardenBlockZ).Centre;
}
