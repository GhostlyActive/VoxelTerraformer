using System.Numerics;

namespace Games.InstantCamera;

internal enum BlockKind : byte
{
    Houses,
    Towers,
    Park,
    Garden,

    /// <summary>Set aside for something that stands there by itself: the film studio, the stadium, the river</summary>
    Sight,
}

/// <summary>
/// A house lot, or along a boulevard a pair of them for a shop. The front faces the street on
/// the lot's west or east side.
/// </summary>
internal readonly record struct Lot(int MinX, int MinZ, int MaxX, int MaxZ, bool FrontWest, bool Shop, uint Seed)
{
    public int Depth => MaxX - MinX;

    /// <summary>Rows from the front lot line inwards, 0 at the sidewalk</summary>
    public int FromFront(int x) => FrontWest ? x - MinX : MaxX - 1 - x;

    /// <summary>The x of the row this many rows in from the front</summary>
    public int AtDepth(int rows) => FrontWest ? MinX + rows : MaxX - 1 - rows;
}

/// <summary>A sixth of a block among the high-rises: room for one tower and the plaza around it</summary>
internal readonly record struct Parcel(int MinX, int MinZ, int MaxX, int MaxZ, uint Seed);

/// <summary>
/// What each block of the grid is used for: a cluster of towers downtown and a smaller one on the
/// Westside, the sculpture garden on the boulevard between them, a park here and there, and
/// houses everywhere else, with shops on the boulevards.
/// </summary>
internal static class CityPlan
{
    /// <summary>Frontage of one house lot</summary>
    public const int LotWidth = 16;

    /// <summary>The block of the sculpture garden, on the boulevard between downtown and the Westside</summary>
    public const int GardenBlockX = -4;
    public const int GardenBlockZ = 0;

    /// <summary>The block of the film studio, at the foot of the mountains north of downtown</summary>
    public const int StudioBlockX = 2;
    public const int StudioBlockZ = -3;

    /// <summary>The block of the stadium, south of the Westside</summary>
    public const int StadiumBlockX = -6;
    public const int StadiumBlockZ = 2;

    /// <summary>The column of blocks the river runs down, east of downtown, and the block it starts in</summary>
    public const int RiverBlockX = 4;
    public const int RiverHeadBlockZ = -3;

    private const float DowntownRadius = 300f;
    private const float WestsideRadius = 180f;
    private const float ParkShare = 0.07f;

    public static BlockKind KindOf(in CityBlock block)
    {
        if (block.X == GardenBlockX && block.Z == GardenBlockZ) return BlockKind.Garden;
        if (block.X == StudioBlockX && block.Z == StudioBlockZ) return BlockKind.Sight;
        if (block.X == StadiumBlockX && block.Z == StadiumBlockZ) return BlockKind.Sight;
        if (block.X == RiverBlockX && block.Z >= RiverHeadBlockZ) return BlockKind.Sight;
        if (Towerness(block.Centre) > 0f) return BlockKind.Towers;

        return CityHash.Unit(CityHash.Mix(block.X, block.Z, 17), 0) < ParkShare ? BlockKind.Park : BlockKind.Houses;
    }

    /// <summary>How high the towers grow here: 1 at the heart of downtown, about half on the Westside, 0 outside both</summary>
    public static float Towerness(Vector2 position)
    {
        float downtown = 1f - Vector2.Distance(position, CityTerrain.Downtown) / DowntownRadius;
        float westside = 0.55f * (1f - Vector2.Distance(position, CityTerrain.Westside) / WestsideRadius);
        return MathF.Max(0f, MathF.Max(downtown, westside));
    }

    /// <summary>Is the place inside downtown rather than the Westside cluster?</summary>
    public static bool IsDowntown(Vector2 position)
        => Vector2.Distance(position, CityTerrain.Downtown) < Vector2.Distance(position, CityTerrain.Westside);

    /// <summary>
    /// The lot of a column inside a block of houses. The block is split down the middle; each
    /// half is a row of lots facing the street on its side, and a row facing a boulevard holds
    /// shops on double lots instead of houses.
    /// </summary>
    public static Lot LotAt(in CityBlock block, int x, int z)
    {
        int middle = block.MinX + block.Width / 2;
        bool frontWest = x < middle;
        int streetIndex = frontWest ? block.X : block.X + 1;
        bool shop = CityGrid.IsBoulevard(true, streetIndex);

        int count = Math.Max(1, block.Length / LotWidth);
        if (shop) count = Math.Max(1, count / 2);

        int index = Math.Min(count - 1, (z - block.MinZ) * count / block.Length);
        int minZ = block.MinZ + index * block.Length / count;
        int maxZ = block.MinZ + (index + 1) * block.Length / count;

        return new Lot(
            frontWest ? block.MinX : middle,
            minZ,
            frontWest ? middle : block.MaxX,
            maxZ,
            frontWest,
            shop,
            CityHash.Mix(block.X, block.Z, index, frontWest ? 1 : 2));
    }

    /// <summary>The parcel of a column in a block of towers: the block in two by three</summary>
    public static Parcel ParcelAt(in CityBlock block, int x, int z)
    {
        int column = Math.Min(1, (x - block.MinX) * 2 / block.Width);
        int row = Math.Min(2, (z - block.MinZ) * 3 / block.Length);

        return new Parcel(
            block.MinX + column * block.Width / 2,
            block.MinZ + row * block.Length / 3,
            block.MinX + (column + 1) * block.Width / 2,
            block.MinZ + (row + 1) * block.Length / 3,
            CityHash.Mix(block.X, block.Z, column, row + 10));
    }
}
