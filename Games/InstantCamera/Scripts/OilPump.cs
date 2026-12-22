using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// An oil pump on the slope above the western beach, one of a handful: the kind that nods, a
/// beam on a post with a horse's head at one end and the crank with its weights at the other.
/// The city grew up around fields of them, and some still stand between the houses and the sea.
/// </summary>
internal sealed class OilPump : Landmark
{
    /// <summary>Where the pumps stand: how far south, and how far inland from the water</summary>
    private static readonly (int Z, int Inland)[] Field =
    {
        (250, 82), (292, 104), (334, 86), (372, 108), (414, 90),
    };

    private readonly CityMaterials _materials;
    private readonly int _x;
    private readonly int _z;
    private readonly int _ground;

    public override Box Bounds { get; }

    private OilPump(CityMaterials materials, int x, int z)
    {
        _materials = materials;
        _x = x;
        _z = z;

        // On a pad at the height of the highest ground under it
        for (int dz = -2; dz <= 2; dz++)
        for (int dx = -7; dx <= 6; dx++)
            _ground = Math.Max(_ground, CityTerrain.Sample(x + dx, z + dz).Ground);

        Bounds = new Box(x - 7, _ground - 6, z - 2, x + 6, _ground + 10, z + 2);
    }

    /// <summary>The pumps of the field that stand on open slope: neither on the beach nor in the city</summary>
    public static IEnumerable<OilPump> OfTheField(CityMaterials materials)
    {
        foreach ((int z, int inland) in Field)
        {
            int x = CityTerrain.WestShore(z) + inland;
            LandSample land = CityTerrain.Sample(x, z);
            if (!land.IsSea && !land.IsBeach && !land.IsPlain) yield return new OilPump(materials, x, z);
        }
    }

    public override bool Covers(int x, int z) => Math.Abs(x - _x) <= 10 && Math.Abs(z - _z) <= 6;

    public override byte? BlockAt(int x, int y, int z)
    {
        int along = x - _x;
        int across = z - _z;
        int up = y - _ground;

        // The pad, down to the slope
        if (up < 0) return y >= GroundAt(x, z) ? _materials.Concrete : null;
        if (up == 0) return Math.Abs(across) <= 1 ? _materials.Steel : _materials.Concrete;

        // The motor behind the crank
        if (along <= -6) return across <= 0 && across >= -1 && up <= 2 ? _materials.Machinery : null;

        if (Math.Abs(across) == 1)
        {
            // The post's two legs, and the crank's two weights
            if (along == 0) return up <= 5 ? _materials.Rust : null;
            return along is -4 or -3 && up >= 1 && up <= 4 ? _materials.Steel : null;
        }

        if (across != 0) return null;

        // The beam, a little higher at the head than at the crank, and what hangs on it
        int beam = 6 + (along >= 2 ? 1 : along <= -3 ? -1 : 0);
        if (along >= -5 && along <= 4 && up == beam) return _materials.Rust;
        if (along == 0 && up == 5) return _materials.Rust;
        if (along == 5) return up >= 4 && up <= 8 ? _materials.Rust : up < 4 ? _materials.Steel : null;

        // The rod from the beam's tail down to the crank
        return along == -5 && up is 3 or 4 ? _materials.Steel : null;
    }
}
