using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// A lifeguard tower on the beach: a cabin on four stilts with a band of windows towards the
/// water, a deck around it, a ramp down to the sand behind it and a flag on the roof. They
/// stand along both coasts, a couple of hundred paces apart.
/// </summary>
internal sealed class LifeguardTower : Landmark
{
    private const int Spacing = 140;
    private const int FromTheWater = 24;

    /// <summary>The furthest the tower and its ramp reach from its middle</summary>
    private const int Reach = 10;

    private readonly CityMaterials _materials;
    private readonly int _x;
    private readonly int _z;
    private readonly int _ground;
    private readonly bool _seaToTheSouth;
    private readonly byte _paint;

    public override Box Bounds { get; }

    private LifeguardTower(CityMaterials materials, int x, int z, bool seaToTheSouth)
    {
        _materials = materials;
        _x = x;
        _z = z;
        _ground = CityTerrain.Sample(x, z).Ground;
        _seaToTheSouth = seaToTheSouth;
        _paint = CityHash.Pick(CityHash.Mix(x, z, 77), 0, new[] { materials.Stucco[5], materials.Stucco[0], materials.Stucco[4] });

        Bounds = new Box(x - Reach, _ground - 1, z - Reach, x + Reach, _ground + 12, z + Reach);
    }

    /// <summary>The towers of both coasts, except where something else stands on the beach</summary>
    public static IEnumerable<LifeguardTower> Along(CityMaterials materials, Func<int, int, bool> taken)
    {
        for (int x = -940; x <= 1100; x += Spacing)
        {
            int z = CityTerrain.SouthShore(x) - FromTheWater;
            if (Free(x, z, taken)) yield return new LifeguardTower(materials, x, z, seaToTheSouth: true);
        }

        for (int z = -150; z <= 1000; z += Spacing)
        {
            int x = CityTerrain.WestShore(z) + FromTheWater;
            if (Free(x, z, taken)) yield return new LifeguardTower(materials, x, z, seaToTheSouth: false);
        }
    }

    /// <summary>Sand under the tower, and nothing else standing within its reach</summary>
    private static bool Free(int x, int z, Func<int, int, bool> taken)
    {
        if (!CityTerrain.Sample(x, z).IsBeach) return false;

        for (int dz = -Reach; dz <= Reach; dz += Reach)
        for (int dx = -Reach; dx <= Reach; dx += Reach)
            if (taken(x + dx, z + dz)) return false;

        return true;
    }

    public override bool Covers(int x, int z) => Math.Abs(x - _x) <= 5 && Math.Abs(z - _z) <= 5;

    public override byte? BlockAt(int x, int y, int z)
    {
        // Across the beach, and from the land towards the water
        int across = _seaToTheSouth ? x - _x : z - _z;
        int seaward = _seaToTheSouth ? z - _z : _x - x;
        int up = y - _ground;

        if (up < 0) return null;

        // The ramp, down from the deck to the sand behind the tower
        if (seaward < -3)
        {
            int down = (-seaward - 3 + 1) / 2;
            return Math.Abs(across) <= 1 && up == 3 - down && up >= 0 ? _materials.Planks : null;
        }

        int wide = Math.Max(Math.Abs(across), Math.Abs(seaward));
        if (wide > 3) return null;

        if (up < 3) return Math.Abs(across) == 2 && Math.Abs(seaward) == 2 ? _materials.PlanksDark : null;
        if (up == 3) return _materials.Planks;
        if (up == 7) return _materials.Awnings[2];

        // The flag on the roof's corner
        if (up > 7) return across == 2 && seaward == 2 ? up == 11 ? _materials.Awnings[0] : up < 11 ? _materials.Steel : null : null;

        if (wide == 3) return up == 4 && !(seaward == -3 && Math.Abs(across) <= 1) ? _materials.PlanksDark : null;
        if (wide < 2) return null;

        if (seaward == -2 && across == 0 && up <= 5) return null;
        return up == 5 && seaward == 2 && Math.Abs(across) <= 1 ? _materials.Window : _paint;
    }
}
