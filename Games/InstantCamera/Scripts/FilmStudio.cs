using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// A film studio on a block of its own, behind a wall with one gate: three sound stages,
/// windowless halls with their numbers on the wall; the water tower every studio lot has; and
/// a backlot, a street of house fronts with nothing behind them but the struts that hold them
/// up. From the street it is a town. A photograph from the side tells on it.
/// </summary>
internal sealed class FilmStudio : Landmark
{
    private const int WallHeight = 3;
    private const int GateFrom = 58;
    private const int GateTo = 69;

    private const int StageWest = 44;
    private const int StageWide = 36;
    private const int StageLong = 34;
    private const int StageHeight = 13;
    private static readonly int[] StagesFrom = { 6, 47, 88 };

    private const int TowerAcross = 22;
    private const int TowerAlong = 64;
    private const int TankFrom = 16;

    /// <summary>The backlot's two rows of fronts, and how long one front is</summary>
    private const int FrontsWest = 12;
    private const int FrontsEast = 30;
    private const int FrontLong = 9;
    private static readonly (int From, int To)[] Backlots = { (6, 51), (78, 123) };

    private readonly CityMaterials _materials;
    private readonly CityBlock _block;

    public override Box Bounds { get; }

    public FilmStudio(CityMaterials materials)
    {
        _materials = materials;
        _block = CityGrid.Block(CityPlan.StudioBlockX, CityPlan.StudioBlockZ);

        int ground = CityTerrain.CityLevel;
        Bounds = new Box(_block.MinX, ground - 1, _block.MinZ, _block.MaxX - 1, ground + 30, _block.MaxZ - 1);
    }

    /// <summary>On the sidewalk outside the gate, looking in at the water tower</summary>
    public override CityStart? Start => new CityStart(new Vector3(_block.MinX - 1.5f, CityTerrain.CityLevel, _block.MinZ + (GateFrom + GateTo) * 0.5f + 0.5f), "At the gate of the film studio")
    {
        LookAt = new Vector3(_block.MinX + TowerAcross, CityTerrain.CityLevel + 16f, _block.MinZ + TowerAlong),
    };

    public override byte? BlockAt(int x, int y, int z)
    {
        int across = x - _block.MinX;
        int along = z - _block.MinZ;
        int up = y - CityTerrain.CityLevel;

        if (up < 0) return _materials.Asphalt;

        return Wall(across, along, up) ?? Stage(across, along, up) ?? WaterTower(across - TowerAcross, along - TowerAlong, up) ?? Backlot(across, along, up);
    }

    /// <summary>The wall round the lot, and in the middle of its west side the gate: two tall posts and a beam</summary>
    private byte? Wall(int across, int along, int up)
    {
        bool edge = across == 0 || across == _block.Width - 1 || along == 0 || along == _block.Length - 1;
        if (!edge) return null;

        if (across == 0 && along >= GateFrom - 1 && along <= GateTo + 1)
        {
            bool post = along == GateFrom - 1 || along == GateTo + 1;
            if (post) return up <= 8 ? _materials.SignWhite : null;
            return up == 7 ? _materials.Gallery.Gold : up == 8 ? _materials.SignWhite : null;
        }

        return up < WallHeight ? _materials.Stucco[1] : null;
    }

    /// <summary>A sound stage: a hall with a barrel roof, a tall door, and its number beside the door</summary>
    private byte? Stage(int across, int along, int up)
    {
        int east = across - StageWest;
        if (east < 0 || east >= StageWide) return null;

        for (int stage = 0; stage < StagesFrom.Length; stage++)
        {
            int south = along - StagesFrom[stage];
            if (south < 0 || south >= StageLong) continue;

            int roof = StageHeight + (int)MathF.Round(2.6f * MathF.Sin(MathF.PI * (east + 0.5f) / StageWide));
            if (up > roof) return null;
            if (up == roof) return _materials.Roof;

            bool wall = east == 0 || east == StageWide - 1 || south == 0 || south == StageLong - 1;
            if (!wall) return up >= StageHeight ? null : BlockRegistry.Air;

            if (east == 0)
            {
                // The door, and to its right the number as tall as the door
                if (south >= 14 && south <= 19 && up <= 6) return _materials.Steel;

                int column = south - 23;
                int row = BlockFont.Height - 1 - (up - 3);
                if (BlockFont.Dot((char)('1' + stage), column, row)) return _materials.Awnings[2];
            }

            return up == 0 ? _materials.ShopWalls[3] : _materials.ShopWalls[0];
        }

        return null;
    }

    /// <summary>The water tower, seen from the middle of its foot: four legs, two rings of braces, a tank with a painted band and a pointed roof</summary>
    private byte? WaterTower(int u, int w, int up)
    {
        if (Math.Abs(u) > 5 || Math.Abs(w) > 5) return null;

        if (up < TankFrom)
        {
            bool leg = Math.Abs(u) == 3 && Math.Abs(w) == 3;
            bool brace = (up == 5 || up == 10) && Math.Max(Math.Abs(u), Math.Abs(w)) == 3;
            bool pipe = u == 0 && w == 0;
            return leg || brace || pipe ? _materials.Steel : null;
        }

        float distance = MathF.Sqrt(u * u + w * w);
        int high = up - TankFrom;

        if (high <= 6) return distance <= 4.6f ? high is 3 or 4 ? _materials.Awnings[0] : _materials.SignWhite : null;

        float reach = 4.6f - (high - 6) * 1.5f;
        return reach > 0f && distance <= reach ? _materials.Steel : null;
    }

    /// <summary>
    /// The backlot: two rows of fronts along a street. A front is one block thick, painted and
    /// windowed towards the street; behind it two struts run down to the ground and that is all.
    /// </summary>
    private byte? Backlot(int across, int along, int up)
    {
        foreach ((int from, int to) in Backlots)
        {
            if (along < from || along >= to) continue;

            int front = (along - from) / FrontLong;
            int within = (along - from) % FrontLong;

            return Front(FrontsWest - across, from + front, within, up, behindIsWest: true) ??
                   Front(across - FrontsEast, from + front, within, up, behindIsWest: false);
        }

        return null;
    }

    /// <summary>One front, seen from its own row: <paramref name="behind"/> counts blocks back from it, away from the street</summary>
    private byte? Front(int behind, int number, int within, int up, bool behindIsWest)
    {
        uint seed = CityHash.Mix(number, behindIsWest ? 1 : 2, 4242);
        int height = CityHash.Range(seed, 0, 7, 11);
        if (up >= height) return null;

        if (behind > 0)
        {
            // A strut near each end, from the top of the front down to the ground behind it
            bool strut = (within == 1 || within == FrontLong - 2) && up == height - 1 - behind;
            return strut ? _materials.PlanksDark : null;
        }

        if (behind < 0) return null;

        byte paint = CityHash.Unit(seed, 1) < 0.35f ? _materials.ShopWalls[1] : CityHash.Pick(seed, 2, _materials.Stucco);

        if (up == height - 1) return _materials.SignWhite;
        if (within == 4 && up <= 2) return _materials.Door;
        if (up is 1 or 2 && within is 1 or 2 or 6 or 7) return _materials.TowerGlass[0];

        bool window = within is 2 or 3 or 5 or 6 && (up is 4 or 5 || (up is 7 or 8 && height >= 10));
        return window ? _materials.Window : paint;
    }
}
