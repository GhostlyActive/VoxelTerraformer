namespace Games.InstantCamera;

internal enum TowerFacade : byte
{
    /// <summary>Glass between a grid of mullions and floor bands</summary>
    Curtain,

    /// <summary>Stone with rows of separate windows</summary>
    Punched,

    /// <summary>Stone and glass in horizontal stripes</summary>
    Ribbon,
}

internal enum TowerTop : byte
{
    /// <summary>A plain roof with a box of machinery in the middle</summary>
    Flat,

    /// <summary>A landing pad painted on the roof, the way the towers of Los Angeles carry them</summary>
    Helipad,

    Spire,

    /// <summary>The top floors wrapped in a solid band</summary>
    Crown,
}

/// <summary>
/// A high-rise on a parcel: square or round, up to three tiers stepping back as it rises, a
/// lobby of glass at the street and one of a few facades and roofs. The inside is solid, so a
/// photograph that cuts through a tower shows a clean core rather than hollow floors, and the
/// mesher pays only for the faces anyone can see.
/// </summary>
internal readonly record struct Tower(
    int MinX, int MinZ, int MaxX, int MaxZ,
    int Height,
    bool Round,
    int Tiers,
    int Setback,
    TowerFacade Facade,
    TowerTop Top,
    int SpireHeight,
    byte Skin,
    byte Frame)
{
    private const int FloorHeight = 4;
    private const int LobbyHeight = 5;
    private const int CrownRows = 6;
    private const int HelipadRadius = 7;

    /// <summary>The highest roof any tower may have</summary>
    internal const int MaxHeight = 196;

    /// <summary>Rows above the street the tip of a spire may reach, a few under the top of a 256-row world</summary>
    private const int MaxReach = 210;

    /// <summary>The tower on a parcel, or null when the parcel is left as a plaza</summary>
    public static Tower? Plan(in Parcel parcel, float towerness, CityMaterials materials)
    {
        uint seed = parcel.Seed;
        if (CityHash.Unit(seed, 0) < 0.12f) return null;

        int minX = parcel.MinX + CityHash.Range(seed, 1, 2, 6);
        int maxX = parcel.MaxX - CityHash.Range(seed, 2, 2, 6);
        int minZ = parcel.MinZ + CityHash.Range(seed, 3, 2, 7);
        int maxZ = parcel.MaxZ - CityHash.Range(seed, 4, 2, 7);

        // A slab: one side pulled in a long way, the tower turns into a wall of glass
        if (CityHash.Unit(seed, 5) < 0.15f)
        {
            if (CityHash.Unit(seed, 6) < 0.5f) maxX = minX + Math.Max(12, (maxX - minX) / 2);
            else maxZ = minZ + Math.Max(12, (maxZ - minZ) / 2);
        }

        int width = maxX - minX;
        int length = maxZ - minZ;
        if (width < 12 || length < 12) return null;

        int height = (int)(24f + 176f * MathF.Pow(towerness, 1.3f) * (0.6f + 0.5f * CityHash.Unit(seed, 7)));
        height = Math.Min(height, MaxHeight);

        bool round = Math.Min(width, length) >= 24 && CityHash.Unit(seed, 8) < 0.18f;
        int setback = CityHash.Range(seed, 9, 2, 4);
        int tiers = height < 70 ? 1 : CityHash.Unit(seed, 10) switch { < 0.6f => 1, < 0.85f => 2, _ => 3 };

        // The top tier keeps a usable size; without the room the tower stays a single block
        while (tiers > 1 && Math.Min(width, length) - 2 * setback * (tiers - 1) < 14) tiers--;

        float facadeRoll = CityHash.Unit(seed, 11);
        TowerFacade facade = facadeRoll < 0.5f ? TowerFacade.Curtain : facadeRoll < 0.8f ? TowerFacade.Punched : TowerFacade.Ribbon;

        byte skin = facade == TowerFacade.Curtain
            ? CityHash.Pick(seed, 12, materials.TowerGlass)
            : CityHash.Pick(seed, 12, materials.TowerStone);
        byte frame = CityHash.Pick(seed, 13, materials.TowerFrame);

        int topSide = Math.Min(width, length) - 2 * setback * (tiers - 1);
        float topRoll = CityHash.Unit(seed, 14);
        TowerTop top = topRoll switch
        {
            < 0.45f when height >= 60 && topSide >= 2 * HelipadRadius + 4 => TowerTop.Helipad,
            < 0.62f => TowerTop.Spire,
            < 0.78f => TowerTop.Crown,
            _ => TowerTop.Flat,
        };

        int spire = top == TowerTop.Spire ? Math.Min(CityHash.Range(seed, 15, 10, 26), MaxReach - height) : 0;

        return new Tower(minX, minZ, maxX, maxZ, height, round, tiers, setback, facade, top, spire, skin, frame);
    }

    /// <summary>Does the tower stand on this column?</summary>
    public bool Covers(int x, int z) => Inside(0, x, z);

    /// <summary>The blocks of one column, from the street up</summary>
    public void Fill(int x, int z, ColumnWriter column, CityMaterials materials)
    {
        int levels = 0;
        while (levels < Tiers && Inside(levels, x, z)) levels++;
        if (levels == 0) return;

        int ground = CityTerrain.CityLevel;
        int top = TierTop(levels - 1);

        for (int row = 0; row < top; row++)
        {
            int tier = TierAtRow(row);
            byte id;

            if (IsEdge(tier, x, z)) id = FacadeAt(row, x, z, materials);
            else if (row == top - 1) id = RoofAt(levels - 1, x, z, materials);
            else id = materials.Concrete;

            column.Set(ground + row, id);
        }

        bool edge = IsEdge(levels - 1, x, z);
        bool summit = levels == Tiers;

        // A parapet along every roof edge, two rows where the top is crowned
        if (edge)
        {
            column.Set(ground + top, Frame);
            if (summit && Top == TowerTop.Crown) column.Set(ground + top + 1, Frame);
            return;
        }

        if (!summit) return;

        (float centreX, float centreZ) = Centre();
        float dx = MathF.Abs(x + 0.5f - centreX);
        float dz = MathF.Abs(z + 0.5f - centreZ);

        if (Top == TowerTop.Spire)
        {
            if (dx < 1f && dz < 1f) column.Fill(ground + top, ground + top + SpireHeight, Frame);
            else if (dx < 2f && dz < 2f) column.Fill(ground + top, ground + top + 3, materials.Machinery);
        }
        else if (Top is TowerTop.Flat or TowerTop.Crown)
        {
            // The machinery penthouse: a box over the middle third of the roof
            int shrink = Setback * (Tiers - 1);
            float halfX = (MaxX - MinX - 2 * shrink) / 6f;
            float halfZ = (MaxZ - MinZ - 2 * shrink) / 6f;
            if (dx < halfX && dz < halfZ) column.Fill(ground + top, ground + top + 4, materials.Machinery);
        }
    }

    /// <summary>Rows from the street to the roof of a tier; the top tier ends at the full height</summary>
    private int TierTop(int tier)
    {
        if (tier >= Tiers - 1) return Height;
        float share = Tiers == 2 ? 0.7f : tier == 0 ? 0.45f : 0.75f;
        return (int)(Height * share);
    }

    /// <summary>The tier whose outline the building has at this row</summary>
    private int TierAtRow(int row)
    {
        int tier = 0;
        while (tier < Tiers - 1 && row >= TierTop(tier)) tier++;
        return tier;
    }

    private (float X, float Z) Centre() => ((MinX + MaxX) * 0.5f, (MinZ + MaxZ) * 0.5f);

    private bool Inside(int tier, int x, int z)
    {
        int shrink = tier * Setback;

        if (!Round)
            return x >= MinX + shrink && x < MaxX - shrink && z >= MinZ + shrink && z < MaxZ - shrink;

        (float centreX, float centreZ) = Centre();
        float radius = Math.Min(MaxX - MinX, MaxZ - MinZ) * 0.5f - shrink;
        float dx = x + 0.5f - centreX;
        float dz = z + 0.5f - centreZ;
        return dx * dx + dz * dz <= radius * radius;
    }

    private bool IsEdge(int tier, int x, int z)
        => Inside(tier, x, z) &&
           (!Inside(tier, x - 1, z) || !Inside(tier, x + 1, z) || !Inside(tier, x, z - 1) || !Inside(tier, x, z + 1));

    private byte FacadeAt(int row, int x, int z, CityMaterials materials)
    {
        // Running along every face alike: x changes along the north and south faces, z along the others
        int along = x + z;

        if (row < LobbyHeight) return CityGrid.FloorMod(along, 5) == 0 ? Frame : materials.Window;
        if (Top == TowerTop.Crown && row >= Height - CrownRows) return Frame;

        int inFloor = (row - LobbyHeight) % FloorHeight;
        bool windowRow = inFloor is 1 or 2;

        return Facade switch
        {
            TowerFacade.Curtain => inFloor == 0 || CityGrid.FloorMod(along, 4) == 0 ? Frame : Skin,
            TowerFacade.Punched => windowRow && CityGrid.FloorMod(along, 3) != 0 ? materials.Window : Skin,
            _ => windowRow ? materials.Window : Skin,
        };
    }

    private byte RoofAt(int tier, int x, int z, CityMaterials materials)
    {
        if (tier < Tiers - 1 || Top != TowerTop.Helipad) return materials.Roof;

        (float centreX, float centreZ) = Centre();
        float dx = x + 0.5f - centreX;
        float dz = z + 0.5f - centreZ;
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        if (distance > HelipadRadius) return materials.Roof;

        // A white ring around a white H
        bool ring = distance > HelipadRadius - 1f;
        bool legs = MathF.Abs(dx) is >= 1.5f and < 2.5f && MathF.Abs(dz) < 3.5f;
        bool bar = MathF.Abs(dx) < 2.5f && MathF.Abs(dz) <= 0.5f;

        return ring || legs || bar ? materials.RoadPaint : materials.Helipad;
    }
}
