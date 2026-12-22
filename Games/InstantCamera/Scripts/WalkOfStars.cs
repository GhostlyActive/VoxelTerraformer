namespace Games.InstantCamera;

/// <summary>
/// The stars in the sidewalk: along the boulevard through downtown the pavement is dark
/// terrazzo, and every few steps a pink star with a brass middle is set into it, on both
/// sides of the street, from the sculpture garden to the river.
/// </summary>
internal static class WalkOfStars
{
    private const int Spacing = 8;

    /// <summary>The grid line of the boulevard, and the two cross streets the stars run between</summary>
    public static int Street => CityGrid.LineZ(0);
    public static int From => CityGrid.LineX(CityPlan.GardenBlockX);
    public static int To => CityGrid.LineX(CityPlan.RiverBlockX);

    /// <summary>What the walk makes of a sidewalk column, or null where the sidewalk is like any other</summary>
    public static byte? At(int x, int z, CityMaterials materials)
    {
        if (x < From || x >= To) return null;

        int fromRoad = (z >= Street ? z - Street : Street - 1 - z) - CityGrid.RoadHalf(false, 0);
        if (fromRoad < 0 || fromRoad >= CityGrid.HalfWidth(false, 0) - CityGrid.RoadHalf(false, 0)) return null;

        // Not on the corners, where the sidewalk of a cross street comes in
        CityBlock block = CityGrid.BlockAt(x, z);
        if (x < block.MinX || x >= block.MaxX) return null;

        // The boulevard's palms stand on every sixteenth metre, halfway between two stars
        int along = CityGrid.FloorMod(x, Spacing) - Spacing / 2;
        bool whole = x - along - 1 >= block.MinX && x - along + 1 < block.MaxX;
        if (!whole || Math.Abs(along) > 1) return materials.Terrazzo;

        bool middleRow = fromRoad == 1;
        if (along == 0) return middleRow ? materials.Gallery.Gold : materials.Star;

        return middleRow ? materials.Star : materials.Terrazzo;
    }
}
