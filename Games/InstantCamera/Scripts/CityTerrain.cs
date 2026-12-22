using System.Numerics;
using VoxelEngine.MathTools;

namespace Games.InstantCamera;

/// <summary>One column of the land: its first free row, how far it lies from the shore and how high the relief stands</summary>
internal readonly record struct LandSample(int Ground, float Sea, float Relief)
{
    public bool IsSea => Sea > 0f;

    /// <summary>Sand from the water line inland, before the bluff or the gentle slope up to the city</summary>
    public bool IsBeach => Sea <= 0f && Sea > -CityTerrain.BeachWidth;

    /// <summary>Flat city ground at <see cref="CityTerrain.CityLevel"/>, where streets and lots go</summary>
    public bool IsPlain => !IsSea && Ground == CityTerrain.CityLevel && Relief < 0.5f;
}

/// <summary>
/// The lie of the land the city stands on, loosely after Los Angeles: a flat basin with the ocean
/// to the west and south, a high range along the north and east whose peaks carry snow, and a
/// ridge of wooded hills reaching from the coast towards downtown. Where the hills meet the sea
/// they break off in bluffs, further south the city slopes gently down to the beach.
///
/// Everything here is a pure function of the world position, so the generator's worker threads
/// and the search for a place to start agree on every column. North is -Z, east is +X, and
/// downtown stands at the origin.
/// </summary>
internal static class CityTerrain
{
    /// <summary>First free row above the water: the ocean is solid water up to here</summary>
    public const int SeaLevel = 24;

    /// <summary>First free row above the streets; the whole basin is built at this height</summary>
    public const int CityLevel = 40;

    /// <summary>No tree grows above this row, so the high peaks stay bare rock and snow</summary>
    public const int TreeLine = 172;

    /// <summary>Metres of sand between the water and the bluff or the slope behind it</summary>
    public const float BeachWidth = 60f;

    /// <summary>The peaks end here, a few rows under the top of a 256-row world</summary>
    private const int HighestGround = 246;

    public static readonly Vector2 Downtown = new(0f, 0f);
    public static readonly Vector2 Westside = new(-700f, -40f);

    private const int Seed = 4711;

    /// <summary>Metres from the shore: positive out at sea, negative on land</summary>
    public static float SeaDistance(float x, float z)
    {
        float westCoast = -1350f + 130f * MathF.Sin(z * 0.0019f + 0.4f) + 140f * (Noise.Fbm2D(z * 0.004f, 3.7f, Seed + 11, 3, 0.5f, 2f) - 0.5f);
        float southCoast = 1150f + 110f * MathF.Sin(x * 0.0016f + 1.3f) + 140f * (Noise.Fbm2D(x * 0.004f, 8.1f, Seed + 12, 3, 0.5f, 2f) - 0.5f);

        return MathF.Max(westCoast - x, z - southCoast);
    }

    /// <summary>The first row of water at the southern shore, for a line running north to south</summary>
    public static int SouthShore(int x)
    {
        int z = 800;
        while (SeaDistance(x + 0.5f, z + 0.5f) <= 0f) z++;
        return z;
    }

    /// <summary>The first row of water at the western shore, for a line running east to west</summary>
    public static int WestShore(int z)
    {
        int x = -900;
        while (SeaDistance(x + 0.5f, z + 0.5f) <= 0f) x--;
        return x;
    }

    /// <summary>Height of mountains and hills above the basin in metres; 0 on the plain</summary>
    public static float Relief(float x, float z) => MathF.Max(Range(x, z), Hills(x, z));

    /// <summary>
    /// The high range: it rises behind a front line that runs along the north of the basin and
    /// turns south along its east, with foothills first and the bulk of the peaks a few hundred
    /// metres in. Ridged noise gives the crests and the gullies between them.
    /// </summary>
    private static float Range(float x, float z)
    {
        // In the west the front swings south until it meets the hills, so no strip of flat land is left between them
        float northFront = -650f + 110f * MathF.Sin(x * 0.0021f + 1.1f) + 180f * (Noise.Fbm2D(x * 0.003f, 5.3f, Seed + 24, 3, 0.5f, 2f) - 0.5f) +
                           0.15f * MathF.Max(0f, -x - 300f);
        float eastFront = 1200f + 130f * MathF.Sin(z * 0.0017f + 0.3f) + 300f * (Noise.Fbm2D(z * 0.0035f, 9.7f, Seed + 25, 3, 0.5f, 2f) - 0.5f);
        float into = SmoothMax(northFront - z, x - eastFront, 120f);

        float rise = Noise.SmoothStep(0f, 480f, into);
        if (rise <= 0f) return 0f;

        // Ridged noise mostly lands between 0.45 and 0.85: spread that over foothills to peaks,
        // so only the highest crests climb into the snow
        float crests = Noise.SmoothStep(0.35f, 0.95f, Noise.RidgeFbm2D(x * 0.0032f, z * 0.0032f, Seed + 21, 5, 0.5f, 2f));
        float bulk = Noise.Fbm2D(x * 0.0011f, z * 0.0011f, Seed + 22, 3, 0.5f, 2f);

        return rise * (20f + 165f * MathF.Pow(crests, 1.4f) * (0.8f + 0.4f * bulk));
    }

    /// <summary>A ridge of wooded hills from the cliffs on the coast in the north-west to the edge of downtown</summary>
    private static float Hills(float x, float z)
    {
        float ridge = -480f + 70f * MathF.Sin(x * 0.0031f + 0.5f);
        float across = MathF.Abs(z - ridge) / 300f;
        if (across >= 1f) return 0f;

        float end = 1f - Noise.SmoothStep(-380f, -60f, x);
        if (end <= 0f) return 0f;

        float profile = MathF.Cos(across * MathF.PI * 0.5f);
        float crests = Noise.SmoothStep(0.35f, 0.95f, Noise.RidgeFbm2D(x * 0.0055f, z * 0.0055f, Seed + 23, 4, 0.5f, 2f));

        // Kept under the bare rock of the engine's height colours, so the hills stay green
        return profile * profile * end * (30f + 70f * MathF.Pow(crests, 1.3f));
    }

    /// <summary>
    /// The ground of a column: the land, the beach or the sea floor. Mountains that reach the sea
    /// are cut off by the coast's own slope, which is what turns them into cliffs.
    /// </summary>
    public static LandSample Sample(int x, int z)
    {
        float centreX = x + 0.5f;
        float centreZ = z + 0.5f;

        float sea = SeaDistance(centreX, centreZ);
        if (sea > 0f) return new LandSample(SeaFloor(sea), sea, 0f);

        float relief = Relief(centreX, centreZ);
        int ground = (int)MathF.Floor(MathF.Min(CityLevel + relief, CoastHeight(sea, centreZ)));
        return new LandSample(Math.Min(ground, HighestGround), sea, relief);
    }

    /// <summary>Is the column flat city ground at <see cref="CityLevel"/>, where streets and lots go?</summary>
    public static bool IsPlain(int x, int z) => Sample(x, z).IsPlain;

    /// <summary>Is the whole rectangle flat city ground? Checks its corners and its centre; the land is smooth in between.</summary>
    public static bool IsPlainArea(int minX, int minZ, int maxX, int maxZ)
        => IsPlain(minX, minZ) && IsPlain(maxX - 1, minZ) && IsPlain(minX, maxZ - 1) && IsPlain(maxX - 1, maxZ - 1) &&
           IsPlain((minX + maxX) / 2, (minZ + maxZ) / 2);

    /// <summary>The highest the land may stand this far from the sea: the beach, then a bluff or a long slope</summary>
    private static float CoastHeight(float seaDistance, float z)
    {
        if (seaDistance > -BeachWidth)
            return SeaLevel + 1f + -seaDistance / BeachWidth * 2f;

        // Steep bluffs in the north, where the hills come down to the sea; a long, gentle slope
        // in the south, where the city runs out onto the beach
        float slope = 0.12f + 0.75f * (1f - Noise.SmoothStep(-300f, 400f, z));
        return SeaLevel + 3f + (-seaDistance - BeachWidth) * slope;
    }

    private static int SeaFloor(float seaDistance)
        => SeaLevel - 1 - (int)MathF.Min(9f, seaDistance * 0.06f);

    /// <summary>A max with a rounded corner of width <paramref name="k"/>, so two fronts join without a crease</summary>
    private static float SmoothMax(float a, float b, float k)
        => (a + b + MathF.Sqrt((a - b) * (a - b) + k * k)) * 0.5f;
}
