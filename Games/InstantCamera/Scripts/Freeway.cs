using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The freeway: six lanes on stilts over the boulevard south of downtown, past the stadium,
/// from one end of the basin to the other, the way Los Angeles put its freeways over its
/// streets. The boulevard goes on underneath, between the pillars that stand on its sidewalks,
/// and from the slab the skyline is in view all the way.
///
/// In the east it leaves the basin through a cut in the hills and a tunnel. Over the river it
/// hangs in a truss, because nothing stands in the river's bed. And in the west it just stops,
/// short of the ocean: the last spans were never built, and whoever wants to drive on has to
/// bring them along in a photograph. There is no way up for a car either, except one that is
/// put down.
/// </summary>
internal sealed class Freeway : Landmark
{
    /// <summary>The east-west boulevard it runs over</summary>
    public const int Boulevard = 3;

    /// <summary>From the middle to either edge: as wide as the boulevard with its sidewalks</summary>
    public const int HalfWide = 10;

    /// <summary>The row of the slab one drives on top of: nine rows of air between the boulevard and the beams</summary>
    public const int Deck = CityTerrain.CityLevel + 9;

    /// <summary>Metres from one row of pillars to the next, and where the rows stand: clear of every street that crosses underneath</summary>
    public const int Bay = 24;
    public const int FirstPillar = 12;

    /// <summary>The westernmost pillars; the slab goes on a third of a bay beyond them, and ends</summary>
    public const int West = -852;
    public const int Overhang = 8;

    /// <summary>Where the tunnel begins and where it ends, blind, in the hill</summary>
    public const int TunnelMouth = 1512;
    public const int East = 1570;

    /// <summary>Rows of air over the road in the tunnel and under the truss</summary>
    private const int Headroom = 6;

    /// <summary>Where the signs hang, and what they say: the number of the freeway</summary>
    private static readonly int[] Signs = { -612, -132, 276, 828, 1260 };
    private const string Number = "101";

    private readonly CityMaterials _materials;
    private readonly int _middle;
    private readonly int _riverWest;
    private readonly int _riverEast;

    public override Box Bounds { get; }

    /// <summary><paramref name="river"/> is the box of the river: no pillar stands in it</summary>
    public Freeway(CityMaterials materials, Box river)
    {
        _materials = materials;
        _middle = CityGrid.LineZ(Boulevard);

        // The rows of pillars on either bank; between them the truss carries the slab
        _riverWest = PillarsAtOrBefore(river.MinX - 2);
        _riverEast = PillarsAtOrBefore(river.MaxX + 2 + Bay - 1);

        Bounds = new Box(West - Overhang - 3, CityTerrain.CityLevel - 1, _middle - HalfWide, East, Deck + 14, _middle + HalfWide - 1);
    }

    /// <summary>Z of the freeway's middle: the grid line of its boulevard</summary>
    public int Middle => _middle;

    /// <summary>The span the truss carries, from one row of pillars to the other</summary>
    public (int West, int East) RiverSpan => (_riverWest, _riverEast);

    /// <summary>On the slab west of downtown, with the skyline ahead to the left</summary>
    public override CityStart? Start => new CityStart(new Vector3(-300.5f, Deck + 1, _middle + 4.5f), "On the freeway")
    {
        LookAt = new Vector3(CityTerrain.Downtown.X, Deck + 50f, CityTerrain.Downtown.Y),
    };

    /// <summary>The row of pillars at a place or the nearest one west of it</summary>
    private static int PillarsAtOrBefore(int x) => CityGrid.FloorDiv(x - FirstPillar, Bay) * Bay + FirstPillar;

    /// <summary>Does a row of pillars begin at this x, or is this its second column?</summary>
    private static bool OnPillarRow(int x) => (uint)CityGrid.FloorMod(x - FirstPillar, Bay) < 2;

    public override byte? BlockAt(int x, int y, int z)
    {
        int across = z - _middle;
        int ground = GroundAt(x, z);

        // In the hills the land is higher than the road: a cut, and then the tunnel
        if (ground > Deck) return InTheHill(x, y, across, ground);

        if (x < West - Overhang) return Unbuilt(x, y, across);

        if (y == Deck) return Surface(x, across);
        if (y > Deck) return OnTheSlab(x, y, across);

        // Under the slab: the beam on each row of pillars, and the pillars on the sidewalks
        if (!OnPillarRow(x)) return null;
        if (y == Deck - 1) return _materials.Concrete;

        bool overTheRiver = x > _riverWest + 1 && x < _riverEast;
        bool onTheSidewalk = across < -HalfWide + 2 || across >= HalfWide - 2;

        return onTheSidewalk && !overTheRiver && y >= ground ? _materials.Concrete : null;
    }

    /// <summary>The slab from above: asphalt, the broken lines between the lanes, and concrete under what stands on it</summary>
    private byte Surface(int x, int across)
    {
        if (across is -HalfWide or HalfWide - 1 or -1 or 0) return _materials.Concrete;

        // Three lanes a side, two blocks wide, with a line of paint between them
        bool line = across is -7 or -4 or 3 or 6;
        return line && CityGrid.FloorMod(x, 8) < 3 ? _materials.RoadPaint : _materials.Asphalt;
    }

    private byte? OnTheSlab(int x, int y, int across)
    {
        int up = y - Deck;
        bool edge = across is -HalfWide or HalfWide - 1;

        // The end of the road in the west: a barrier in warning colours right across it
        if (x == West - Overhang + 1 && up <= 2 && !edge)
            return CityGrid.FloorMod(across + up, 2) == 0 ? _materials.CentreLine : _materials.Steel;

        if (up == 1 && (edge || across is -1 or 0)) return _materials.Concrete;

        if (x > _riverWest + 1 && x < _riverEast && Truss(x - _riverWest, up, across, edge) is { } steel) return steel;
        if (Sign(x, up, across) is { } sign) return sign;
        if (Lamp(x, up, across) is { } lamp) return lamp;

        // The road is kept clear of whatever grows beside it and hangs over
        return up <= Headroom + 1 ? BlockRegistry.Air : null;
    }

    /// <summary>A lamp on the median in the middle of every bay: a post, an arm out over either side, and a light at each end of it</summary>
    private byte? Lamp(int x, int up, int across)
    {
        if (CityGrid.FloorMod(x, Bay) != 0) return null;

        if (across == 0 && up is >= 2 and <= 6) return _materials.Steel;
        if (up != 6) return null;

        return across switch
        {
            -3 or 2 => _materials.Lamp,
            >= -2 and <= 1 => _materials.Steel,
            _ => null,
        };
    }

    /// <summary>
    /// The truss over the river, on either edge of the slab: posts every eight metres, a chord
    /// along their tops, a strut from the foot of each post to the top of the next, and a beam
    /// across the road wherever a post stands
    /// </summary>
    private byte? Truss(int along, int up, int across, bool edge)
    {
        if (up > Headroom + 1) return null;

        int inPanel = CityGrid.FloorMod(along, 8);

        if (up == Headroom + 1) return edge || inPanel == 0 ? _materials.Steel : null;
        if (!edge || up < 2) return null;

        return inPanel == 0 || inPanel == up ? _materials.Steel : null;
    }

    /// <summary>
    /// A sign across the whole road on two posts, green with the freeway's number in white, to
    /// be read from either side: two boards back to back, each lettered for whoever comes
    /// towards it
    /// </summary>
    private byte? Sign(int x, int up, int across)
    {
        foreach (int at in Signs)
        {
            if (x != at && x != at + 1) continue;

            bool edge = across is -HalfWide or HalfWide - 1;
            if (edge) return up is >= 2 and <= 13 ? _materials.Steel : null;
            if (up is < 5 or > 13) return null;

            // Read from the west one looks east, with north on the left; from the east it is the other way round
            int wide = Number.Length * (BlockFont.Width + 1) - 1;
            int fromTheLeft = x == at ? across + HalfWide - 1 : HalfWide - 2 - across;
            int column = fromTheLeft - (2 * HalfWide - 2 - wide) / 2;
            int row = 12 - up;

            bool dot = column >= 0 && column < wide && column % (BlockFont.Width + 1) < BlockFont.Width &&
                       BlockFont.Dot(Number[column / (BlockFont.Width + 1)], column % (BlockFont.Width + 1), row);

            return dot ? _materials.SignWhite : _materials.SignGreen;
        }

        return null;
    }

    /// <summary>West of the last span: the steel that was to go into the next one sticks out of the slab's end</summary>
    private byte? Unbuilt(int x, int y, int across)
        => y == Deck && x >= West - Overhang - 3 && CityGrid.FloorMod(across + HalfWide, 3) == 1 ? _materials.Rust : null;

    /// <summary>
    /// Where the hills rise over the road: first a cut, open to the sky, then the tunnel, a
    /// mouth of concrete and a few lamps in its roof, which ends blind in the rock
    /// </summary>
    private byte? InTheHill(int x, int y, int across, int ground)
    {
        if (y < Deck) return null;
        if (y == Deck) return Surface(x, across);

        int up = y - Deck;
        bool wall = across is -HalfWide or HalfWide - 1;

        if (x < TunnelMouth)
        {
            // The median goes on through the cut; everything else over the road is air up to the
            // grass, and a little higher, where the trees beside the cut would hang into it
            if (up == 1 && across is -1 or 0) return _materials.Concrete;
            return y < ground || up <= Headroom + 1 ? BlockRegistry.Air : null;
        }

        // The mouth: two columns of concrete from the road to over the roof, and the roof between them
        if (x <= TunnelMouth + 1 && up <= Headroom + 2 && (wall || up > Headroom)) return _materials.Concrete;

        if (wall || up > Headroom + 1) return null;
        if (up == Headroom + 1) return across is -1 or 0 && CityGrid.FloorMod(x, 12) == 0 ? _materials.Lamp : _materials.Concrete;

        return BlockRegistry.Air;
    }
}
