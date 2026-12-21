namespace Games.InstantCamera;

/// <summary>
/// A single-family house on its lot: stucco walls, a hipped roof of red tiles or a flat one behind
/// a parapet, a lawn in front, a driveway down one side and, in every other back yard, a pool.
/// It fills its whole lot, yard included, so the lot needs nothing else.
/// </summary>
internal readonly record struct House(
    int MinX, int MinZ, int MaxX, int MaxZ,
    int WallHeight,
    bool HipRoof,
    bool FrontWest,
    byte Walls,
    int DoorZ,
    int DriveMinZ, int DriveMaxZ, int DriveDepth,
    int PoolMinX, int PoolMinZ, int PoolMaxX, int PoolMaxZ)
{
    private const int DriveWidth = 3;

    public static House Plan(in Lot lot, CityMaterials materials)
    {
        uint seed = lot.Seed;

        int setback = CityHash.Range(seed, 1, 5, 7);
        int depth = CityHash.Range(seed, 2, 10, 14);
        bool driveNorth = CityHash.Unit(seed, 3) < 0.5f;
        int otherSide = CityHash.Range(seed, 4, 1, 2);

        int front = lot.AtDepth(setback);
        int back = lot.AtDepth(setback + depth - 1);
        int minX = Math.Min(front, back);
        int maxX = Math.Max(front, back) + 1;
        int minZ = driveNorth ? lot.MinZ + DriveWidth : lot.MinZ + otherSide;
        int maxZ = driveNorth ? lot.MaxZ - otherSide : lot.MaxZ - DriveWidth;

        int wallHeight = CityHash.Unit(seed, 5) < 0.3f ? 7 : 4;
        bool hipRoof = CityHash.Unit(seed, 6) < 0.55f;
        byte walls = CityHash.Pick(seed, 7, materials.Stucco);
        int doorZ = (minZ + maxZ) / 2;

        int driveMinZ = driveNorth ? lot.MinZ : lot.MaxZ - DriveWidth;

        // The pool lies in the back yard, with room to walk around it on every side
        int yardStart = setback + depth + 2;
        int poolLength = Math.Min(CityHash.Range(seed, 8, 7, 10), lot.Depth - 2 - yardStart);
        int poolMinX = 0, poolMaxX = 0, poolMinZ = 0, poolMaxZ = 0;

        if (CityHash.Unit(seed, 9) < 0.5f && poolLength >= 6)
        {
            int poolWidth = CityHash.Range(seed, 10, 4, 5);
            int near = lot.AtDepth(yardStart);
            int far = lot.AtDepth(yardStart + poolLength - 1);

            poolMinX = Math.Min(near, far);
            poolMaxX = Math.Max(near, far) + 1;
            poolMinZ = doorZ - poolWidth / 2;
            poolMaxZ = poolMinZ + poolWidth;
        }

        return new House(minX, minZ, maxX, maxZ, wallHeight, hipRoof, lot.FrontWest, walls, doorZ,
            driveMinZ, driveMinZ + DriveWidth, setback + depth, poolMinX, poolMinZ, poolMaxX, poolMaxZ);
    }

    /// <summary>Walls, roof and its eaves: what stands on the lot rather than lying on it</summary>
    public bool Covers(int x, int z) => x >= MinX - 1 && x < MaxX + 1 && z >= MinZ - 1 && z < MaxZ + 1;

    public bool InPool(int x, int z) => x >= PoolMinX && x < PoolMaxX && z >= PoolMinZ && z < PoolMaxZ;

    private bool InPoolDeck(int x, int z)
        => PoolMaxX > PoolMinX && x >= PoolMinX - 1 && x < PoolMaxX + 1 && z >= PoolMinZ - 1 && z < PoolMaxZ + 1;

    private bool InWalls(int x, int z) => x >= MinX && x < MaxX && z >= MinZ && z < MaxZ;

    /// <summary>One column of the lot: lawn, driveway or pool, and the house where it stands</summary>
    public void Fill(in Lot lot, int x, int z, ColumnWriter column, CityMaterials materials)
    {
        int ground = CityTerrain.CityLevel;

        if (InPool(x, z))
        {
            column.Set(ground - 3, materials.Concrete);
            column.Fill(ground - 2, ground, materials.Pool);
            return;
        }

        byte surface = materials.Lawn;
        if (InPoolDeck(x, z)) surface = materials.Concrete;
        else if (z >= DriveMinZ && z < DriveMaxZ && lot.FromFront(x) < DriveDepth) surface = materials.Concrete;
        column.Set(ground - 1, surface);

        if (InWalls(x, z)) FillWalls(x, z, column, materials);
        if (HipRoof) FillHipRoof(x, z, column, materials);
    }

    private void FillWalls(int x, int z, ColumnWriter column, CityMaterials materials)
    {
        int ground = CityTerrain.CityLevel;
        bool edgeX = x == MinX || x == MaxX - 1;
        bool edgeZ = z == MinZ || z == MaxZ - 1;

        if (!edgeX && !edgeZ)
        {
            column.Fill(ground, ground + WallHeight, Walls);
            if (!HipRoof) column.Set(ground + WallHeight - 1, materials.Roof);
            return;
        }

        bool corner = edgeX && edgeZ;
        bool front = x == (FrontWest ? MinX : MaxX - 1);

        for (int row = 0; row < WallHeight; row++)
        {
            byte id = Walls;

            if (front && z == DoorZ && row <= 1) id = materials.Door;
            else if (!corner && row % 3 is 1 or 2 && CityGrid.FloorMod(x + z, 3) == 1) id = materials.Window;

            column.Set(ground + row, id);
        }

        if (!HipRoof) column.Set(ground + WallHeight, Walls);
    }

    /// <summary>
    /// Layers of tiles, each two rows in from the one below, so the roof rises at a gentle slope;
    /// the first reaches one row past the walls as eaves.
    /// </summary>
    private void FillHipRoof(int x, int z, ColumnWriter column, CityMaterials materials)
    {
        for (int layer = 0; ; layer++)
        {
            int grow = 1 - 2 * layer;
            if (MinX - grow >= MaxX + grow || MinZ - grow >= MaxZ + grow) return;
            if (x < MinX - grow || x >= MaxX + grow || z < MinZ - grow || z >= MaxZ + grow) return;

            column.Set(CityTerrain.CityLevel + WallHeight + layer, materials.Tiles);
        }
    }
}
