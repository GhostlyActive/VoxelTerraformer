using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The observatory on a shoulder of the hills, with the city at its feet: a long white hall
/// under three copper domes, the big one in the middle open to the south with the telescope
/// looking out of it, on a terrace that is cut into the top of the knoll and walled up where
/// the ground falls away. In front of the hall a lawn, and on it a pillar with a gilded ball.
/// </summary>
internal sealed class Observatory : Landmark
{
    public const int CentreX = -325;
    public const int CentreZ = -515;

    /// <summary>Half the terrace from west to east, and how far it reaches north and south of the middle of the hall</summary>
    private const int HalfWide = 36;
    private const int North = 20;
    private const int South = 28;

    private const int HallHalf = 24;
    private const int HallNorth = -8;
    private const int HallSouth = 6;
    private const int HallHeight = 8;

    /// <summary>The domes stand a block north of the middle of the hall</summary>
    private const int DomeZ = -1;
    private const int BigDome = 9;
    private const int SmallDome = 5;
    private const int WingX = 20;

    private const int MonumentZ = 17;
    private const int Cleared = 34;

    private readonly CityMaterials _materials;

    /// <summary>The first free row above the terrace</summary>
    public int Terrace { get; }

    public override Box Bounds { get; }

    public Observatory(CityMaterials materials)
    {
        _materials = materials;
        Terrace = CityTerrain.Sample(CentreX, CentreZ).Ground;

        int lowest = Terrace;
        for (int z = CentreZ - North; z <= CentreZ + South; z += 4)
        for (int x = CentreX - HalfWide; x <= CentreX + HalfWide; x += 4)
            lowest = Math.Min(lowest, CityTerrain.Sample(x, z).Ground);

        Bounds = new Box(CentreX - HalfWide, lowest - 4, CentreZ - North, CentreX + HalfWide, Terrace + Cleared, CentreZ + South);
    }

    /// <summary>The terrace and a few metres around it: no tree stands half inside what was cleared for it</summary>
    public override bool Covers(int x, int z)
        => x >= Bounds.MinX - 4 && x <= Bounds.MaxX + 4 && z >= Bounds.MinZ - 4 && z <= Bounds.MaxZ + 4;

    public override CityStart? Start => new CityStart(new Vector3(CentreX + 0.5f, Terrace, CentreZ + South - 3.5f), "At the observatory")
    {
        LookAt = new Vector3(CentreX + 0.5f, Terrace + 11f, CentreZ + DomeZ),
    };

    public override byte? BlockAt(int x, int y, int z)
    {
        int u = x - CentreX;
        int w = z - CentreZ;
        int h = y - Terrace;
        bool edge = Math.Abs(u) == HalfWide || w == -North || w == South;

        // Under the terrace: walled up from the ground where the knoll does not reach
        if (h < -1) return y >= GroundAt(x, z) ? edge ? _materials.TowerStone[2] : _materials.Concrete : null;

        if (h == -1)
        {
            bool lawn = w >= 10 && w <= 24 && Math.Abs(u) >= 3 && Math.Abs(u) <= 30;
            return lawn ? _materials.Lawn : _materials.Concrete;
        }

        return Built(u, w, h) ?? (edge && h == 0 ? _materials.TowerStone[2] : BlockRegistry.Air);
    }

    /// <summary>What stands on the terrace at a place, or null for the open air above it</summary>
    private byte? Built(int u, int w, int h)
    {
        byte white = _materials.TowerStone[2];

        if (Monument(u, w, h) is { } monument) return monument;
        if (Dome(u, w - DomeZ, h, BigDome, HallHeight + 1, 3, slit: true) is { } big) return big;
        if (Dome(Math.Abs(u) - WingX, w - DomeZ, h, SmallDome, HallHeight + 1, 2, slit: false) is { } small) return small;

        if (Math.Abs(u) > HallHalf || w < HallNorth || w > HallSouth || h > HallHeight + 1) return null;

        bool wall = Math.Abs(u) == HallHalf || w == HallNorth || w == HallSouth;
        if (h == HallHeight + 1) return wall ? white : null;

        if (h == HallHeight)
        {
            // The hall is open into the big dome above it
            float fromDome = MathF.Sqrt(u * u + (w - DomeZ) * (w - DomeZ));
            return fromDome < BigDome - 2 ? BlockRegistry.Air : white;
        }

        if (!wall) return Telescope(u, w - DomeZ, h) ? _materials.Steel : BlockRegistry.Air;

        if (w == HallSouth && Math.Abs(u) <= 1 && h <= 3) return BlockRegistry.Air;

        bool longSide = w == HallNorth || w == HallSouth;
        bool window = longSide && Math.Abs(u) % 5 == 3 && h >= 2 && h <= 5;
        return window ? _materials.Window : white;
    }

    /// <summary>
    /// A dome on a drum, seen from its own middle: the drum's wall for a few rows from
    /// <paramref name="from"/>, then a shell of copper, with a slit from the drum to the top
    /// on the south side if it is the one with the telescope
    /// </summary>
    private byte? Dome(int u, int w, int h, int radius, int from, int drum, bool slit)
    {
        if (h < from) return null;

        float flat = MathF.Sqrt(u * u + w * w);
        if (flat > radius + 0.5f) return null;

        if (h < from + drum)
            return flat >= radius - 1f ? _materials.TowerStone[2] : slit && Telescope(u, w, h) ? _materials.Steel : null;

        int up = h - (from + drum);
        float fromMiddle = MathF.Sqrt(u * u + w * w + up * up);
        if (fromMiddle >= radius + 0.5f) return null;
        if (fromMiddle < radius - 1f) return slit && Telescope(u, w, h) ? _materials.Steel : null;

        return slit && Math.Abs(u) <= 1 && w > 0 ? BlockRegistry.Air : _materials.Copper;
    }

    /// <summary>
    /// The telescope under the big dome, seen from the dome's middle: a pier up from the floor
    /// of the hall, and on it a tube that points up and south, out through the slit
    /// </summary>
    private static bool Telescope(int u, int w, int h)
    {
        const int pivot = HallHeight + 2;

        if (h <= pivot) return Math.Abs(u) <= 1 && Math.Abs(w) <= 1 && h >= 0;

        // Distance from the line through the pivot that rises a block for every block south
        float along = (h - pivot + w) * 0.5f;
        if (along < -2f || along > 6.5f) return false;

        float offUp = h - pivot - along;
        float offSouth = w - along;
        return u * u + offUp * offUp + offSouth * offSouth <= 1.3f * 1.3f;
    }

    private byte? Monument(int u, int w, int h)
    {
        int south = w - MonumentZ;
        if (Math.Abs(u) > 1 || Math.Abs(south) > 1 || h > 10) return null;
        if (h <= 1) return _materials.TowerStone[2];
        if (u != 0 || south != 0) return null;

        return h == 10 ? _materials.Gallery.Gold : _materials.TowerStone[2];
    }
}
