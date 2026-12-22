namespace Games.InstantCamera;

/// <summary>
/// The lamps of the streets: a post with a lamp on it every few houses, down both sides of
/// every street, on the row of the sidewalk that runs along the lots. By day they are street
/// furniture; after dark they are what lights the street.
/// </summary>
internal static class StreetLamps
{
    /// <summary>Metres from one lamp to the next. The boulevards' palms stand on every sixteenth metre, half a step off.</summary>
    public const int Spacing = 32;

    /// <summary>Rows of post under the lamp</summary>
    public const int PostHeight = 5;

    /// <summary>Metres a lamp keeps from the corner, where the sidewalk of the cross street comes in</summary>
    private const int FromCorner = 3;

    /// <summary>Does a lamp post stand in this column of the city's ground?</summary>
    public static bool At(int x, int z) => Beside(x, z, runsNorthSouth: true) || Beside(z, x, runsNorthSouth: false);

    private static bool Beside(int across, int along, bool runsNorthSouth)
    {
        if (CityGrid.FloorMod(along, Spacing) != 0 || !CityGrid.OnKerbsideRow(across, runsNorthSouth)) return false;

        for (int step = -FromCorner; step <= FromCorner; step++)
            if (CityGrid.InStreet(along + step, !runsNorthSouth)) return false;

        return true;
    }
}
