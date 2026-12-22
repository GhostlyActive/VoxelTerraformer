using System.Numerics;

namespace Games.InstantCamera;

/// <summary>What the street grid puts on the surface of a column</summary>
internal enum Pavement : byte
{
    /// <summary>Not a street: inside a block</summary>
    None,
    Road,
    Sidewalk,
    CentreLine,
    LaneLine,
    Crossing,
}

/// <summary>A city block: its index in the grid and the part of it that is not street</summary>
internal readonly record struct CityBlock(int X, int Z, int MinX, int MinZ, int MaxX, int MaxZ)
{
    public int Width => MaxX - MinX;
    public int Length => MaxZ - MinZ;

    public Vector2 Centre => new((MinX + MaxX) * 0.5f, (MinZ + MaxZ) * 0.5f);
}

/// <summary>
/// The street grid of the basin: long blocks, the way Los Angeles is laid out, with a broad
/// boulevard every few streets. Every street is centred on a grid line; its road has a yellow
/// centre line, the boulevards have lanes, and where a sidewalk crosses a road there is a
/// crossing. Downtown's middle falls on the middle of a block.
/// </summary>
internal static class CityGrid
{
    /// <summary>Metres between two streets running north to south</summary>
    public const int PitchX = 96;

    /// <summary>Metres between two streets running east to west</summary>
    public const int PitchZ = 144;

    private const int OffsetX = PitchX / 2;
    private const int OffsetZ = PitchZ / 2;

    private const int StreetRoadHalf = 4;
    private const int StreetSidewalk = 2;
    private const int BoulevardRoadHalf = 7;
    private const int BoulevardSidewalk = 3;

    /// <summary>Is the street on grid line <paramref name="index"/> a boulevard? Every fourth north-south one, every third east-west one.</summary>
    public static bool IsBoulevard(bool runsNorthSouth, int index)
        => runsNorthSouth ? FloorMod(index, 4) == 0 : FloorMod(index, 3) == 0;

    public static int RoadHalf(bool runsNorthSouth, int index)
        => IsBoulevard(runsNorthSouth, index) ? BoulevardRoadHalf : StreetRoadHalf;

    /// <summary>Half the width of road and sidewalk together, from the grid line out</summary>
    public static int HalfWidth(bool runsNorthSouth, int index)
        => IsBoulevard(runsNorthSouth, index) ? BoulevardRoadHalf + BoulevardSidewalk : StreetRoadHalf + StreetSidewalk;

    /// <summary>X of the grid line a north-south street with this index runs on</summary>
    public static int LineX(int index) => index * PitchX - OffsetX;

    /// <summary>Z of the grid line an east-west street with this index runs on</summary>
    public static int LineZ(int index) => index * PitchZ - OffsetZ;

    /// <summary>The block a column belongs to, street or not; its rectangle is the part between the streets</summary>
    public static CityBlock BlockAt(int x, int z)
    {
        int blockX = FloorDiv(x + OffsetX, PitchX);
        int blockZ = FloorDiv(z + OffsetZ, PitchZ);
        return Block(blockX, blockZ);
    }

    public static CityBlock Block(int blockX, int blockZ) => new(
        blockX, blockZ,
        LineX(blockX) + HalfWidth(true, blockX),
        LineZ(blockZ) + HalfWidth(false, blockZ),
        LineX(blockX + 1) - HalfWidth(true, blockX + 1),
        LineZ(blockZ + 1) - HalfWidth(false, blockZ + 1));

    /// <summary>The street surface of a column, or <see cref="Pavement.None"/> inside a block</summary>
    public static Pavement PavementAt(int x, int z)
    {
        StreetSpot northSouth = Across(x, PitchX, OffsetX, true);
        StreetSpot eastWest = Across(z, PitchZ, OffsetZ, false);

        bool roadNorthSouth = northSouth.Inside && northSouth.Distance < RoadHalf(true, northSouth.Index);
        bool roadEastWest = eastWest.Inside && eastWest.Distance < RoadHalf(false, eastWest.Index);

        // Plain asphalt where two roads meet: no line runs through an intersection
        if (roadNorthSouth && roadEastWest) return Pavement.Road;

        if (roadNorthSouth) return Markings(northSouth, eastWest, x, z);
        if (roadEastWest) return Markings(eastWest, northSouth, z, x);

        return northSouth.Inside || eastWest.Inside ? Pavement.Sidewalk : Pavement.None;
    }

    /// <summary>Paint on a road: the crossing where a sidewalk meets it, the centre line, and the lanes of a boulevard</summary>
    private static Pavement Markings(StreetSpot road, StreetSpot crossStreet, int across, int along)
    {
        // The other street's sidewalk carries on over this road as a zebra crossing, its
        // stripes running with the traffic
        if (crossStreet.Inside) return (across & 1) == 0 ? Pavement.Crossing : Pavement.Road;

        // A single row on one side of the grid line, so the line comes out one block wide
        if (road.Distance == 0 && road.FarSide) return Pavement.CentreLine;

        bool boulevard = IsBoulevard(road.RunsNorthSouth, road.Index);
        if (boulevard && road.Distance == 3 && ((along >> 2) & 1) == 0) return Pavement.LaneLine;

        return Pavement.Road;
    }

    /// <summary>Where a coordinate lies relative to the nearest street across that axis</summary>
    private readonly record struct StreetSpot(bool Inside, int Index, int Distance, bool FarSide, bool RunsNorthSouth);

    private static StreetSpot Across(int coordinate, int pitch, int offset, bool runsNorthSouth)
    {
        int block = FloorDiv(coordinate + offset, pitch);
        int local = coordinate + offset - block * pitch;

        // Rows counted out from the grid line on either side: 0 is the row right next to it.
        // The row past the line on the block's own side (local 0) is the street's far side.
        int fromNear = local;
        int fromFar = pitch - 1 - local;

        if (fromNear < HalfWidth(runsNorthSouth, block))
            return new StreetSpot(true, block, fromNear, true, runsNorthSouth);

        if (fromFar < HalfWidth(runsNorthSouth, block + 1))
            return new StreetSpot(true, block + 1, fromFar, false, runsNorthSouth);

        return new StreetSpot(false, 0, 0, false, runsNorthSouth);
    }

    /// <summary>Does a street running this way take up the coordinate across it, road or sidewalk?</summary>
    public static bool InStreet(int coordinate, bool runsNorthSouth) => Across(coordinate, runsNorthSouth).Inside;

    /// <summary>Is the coordinate on the last row of such a street's sidewalk, the one along the lots?</summary>
    public static bool OnKerbsideRow(int coordinate, bool runsNorthSouth)
    {
        StreetSpot spot = Across(coordinate, runsNorthSouth);
        return spot.Inside && spot.Distance == HalfWidth(runsNorthSouth, spot.Index) - 1;
    }

    private static StreetSpot Across(int coordinate, bool runsNorthSouth)
        => runsNorthSouth ? Across(coordinate, PitchX, OffsetX, true) : Across(coordinate, PitchZ, OffsetZ, false);

    public static int FloorDiv(int value, int divisor)
        => value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

    public static int FloorMod(int value, int divisor) => value - FloorDiv(value, divisor) * divisor;
}
