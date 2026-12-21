namespace Games.InstantCamera;

/// <summary>
/// A shop on a double lot along a boulevard: either a building of one to four floors right behind
/// the sidewalk, with shop windows, an awning and parking at the back, or a strip mall, a low row
/// of shops at the back of a car park.
/// </summary>
internal readonly record struct Shop(
    int MinX, int MinZ, int MaxX, int MaxZ,
    int WallHeight,
    bool StripMall,
    bool FrontWest,
    int FrontRows,
    byte Walls,
    byte Awning,
    uint Seed)
{
    private const int BayWidth = 3;
    private const int BayDepth = 6;

    public static Shop Plan(in Lot lot, CityMaterials materials)
    {
        uint seed = lot.Seed;

        bool stripMall = CityHash.Unit(seed, 1) < 0.4f;
        int depth = stripMall ? CityHash.Range(seed, 2, 12, 14) : CityHash.Range(seed, 2, 16, 26);
        int frontRows = stripMall ? lot.Depth - 2 - depth : 1;
        int floors = stripMall ? 1 : CityHash.Range(seed, 3, 1, 4);

        int front = lot.AtDepth(frontRows);
        int back = lot.AtDepth(frontRows + depth - 1);

        return new Shop(
            Math.Min(front, back), lot.MinZ + 1, Math.Max(front, back) + 1, lot.MaxZ - 1,
            4 * floors + 1,
            stripMall,
            lot.FrontWest,
            frontRows,
            CityHash.Pick(seed, 4, materials.ShopWalls),
            CityHash.Pick(seed, 5, materials.Awnings),
            seed);
    }

    public bool Covers(int x, int z) => x >= MinX && x < MaxX && z >= MinZ && z < MaxZ;

    public void Fill(in Lot lot, int x, int z, ColumnWriter column, CityMaterials materials)
    {
        int ground = CityTerrain.CityLevel;

        if (!Covers(x, z))
        {
            int fromFront = lot.FromFront(x);
            bool walkway = fromFront == FrontRows - 1 || (!StripMall && fromFront < FrontRows);

            column.Set(ground - 1, walkway ? materials.Concrete : IsBayLine(lot, x, z) ? materials.RoadPaint : materials.Asphalt);

            // The awning hangs over the walkway in front of the shop windows
            if (fromFront == FrontRows - 1 && z > MinZ && z < MaxZ - 1) column.Set(ground + 3, Awning);
            return;
        }

        column.Set(ground - 1, materials.Concrete);

        bool edgeX = x == MinX || x == MaxX - 1;
        bool edgeZ = z == MinZ || z == MaxZ - 1;

        if (!edgeX && !edgeZ)
        {
            column.Fill(ground, ground + WallHeight - 1, Walls);
            column.Set(ground + WallHeight - 1, materials.Roof);
            if (IsMachinery(x, z)) column.Set(ground + WallHeight, materials.Machinery);
            return;
        }

        bool corner = edgeX && edgeZ;
        bool front = x == (FrontWest ? MinX : MaxX - 1);

        for (int row = 0; row < WallHeight; row++)
        {
            byte id = Walls;

            if (front && !corner && row < 3)
                id = CityGrid.FloorMod(z, 4) == 0 ? materials.TowerFrame[0] : materials.TowerGlass[0];
            else if (!corner && row >= 4 && row % 4 is 1 or 2 && CityGrid.FloorMod(x + z, 3) != 0 && (front || CityGrid.FloorMod(x + z, 6) < 3))
                id = materials.Window;

            column.Set(ground + row, id);
        }

        column.Set(ground + WallHeight, Walls);
    }

    /// <summary>White lines between the parking bays: along the walkway and the street for a strip mall, along the back for a shop at the street</summary>
    private bool IsBayLine(in Lot lot, int x, int z)
    {
        if (CityGrid.FloorMod(z - lot.MinZ, BayWidth) != 0) return false;

        int fromFront = lot.FromFront(x);
        int backRows = lot.Depth - 1 - fromFront;

        if (StripMall)
            return (fromFront >= FrontRows - 1 - BayDepth && fromFront < FrontRows - 1) || (fromFront >= 1 && fromFront <= BayDepth);

        return backRows < BayDepth;
    }

    /// <summary>A box of air conditioning on the roof, somewhere away from the edges</summary>
    private bool IsMachinery(int x, int z)
    {
        int boxX = MinX + 2 + (int)(CityHash.Unit(Seed, 6) * Math.Max(1, MaxX - MinX - 6));
        int boxZ = MinZ + 2 + (int)(CityHash.Unit(Seed, 7) * Math.Max(1, MaxZ - MinZ - 6));
        return x >= boxX && x < boxX + 2 && z >= boxZ && z < boxZ + 3;
    }
}
