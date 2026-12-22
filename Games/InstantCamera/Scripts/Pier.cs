using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The pier at the southern end of the boulevard through downtown: a promenade down the slope
/// from where the street ends, then a deck of planks on piles, over the sand and a long way
/// out over the water, with booths along one side, lamps along both, and at its far end a
/// platform for a carousel and the big wheel. The wheel itself turns, so it is no part of the
/// world: <see cref="FerrisWheel"/> hangs it between the two frames that stand here for it.
/// </summary>
internal sealed class Pier : Landmark
{
    /// <summary>The row the planks lie in: six metres over the water</summary>
    public const int DeckRow = CityTerrain.SeaLevel + 6;

    private const int HalfWide = 8;
    private const int PlatformHalf = 24;
    private const int PlatformLong = 64;
    private const int OutToSea = 150;
    private const int PromenadeHalf = 7;

    /// <summary>Booths every so many metres, each this long, from this far behind the arch</summary>
    private const int BoothPitch = 14;
    private const int BoothLong = 5;
    private const int BoothsFrom = 30;

    public const int WheelRadius = 17;

    private readonly CityMaterials _materials;

    /// <summary>The line the pier runs along, the boulevard's own</summary>
    public int X { get; }

    /// <summary>Where the street ends, where the planks begin, and where they end out at sea</summary>
    public int StreetEnd { get; }
    public int LandEnd { get; }
    public int SeaEnd { get; }

    /// <summary>The middle of the big wheel: its axle runs north to south, so it shows its face to the beach</summary>
    public Vector3 Hub { get; }

    public override Box Bounds { get; }

    public Pier(CityMaterials materials)
    {
        _materials = materials;
        X = CityGrid.LineX(0);

        int shore = CityTerrain.SouthShore(X);

        // The planks start where the slope has come down to them
        int land = shore;
        while (CityTerrain.Sample(X, land - 1).Ground <= DeckRow + 1) land--;

        int street = land;
        while (!CityTerrain.IsPlain(X, street)) street--;

        StreetEnd = street;
        LandEnd = land;
        SeaEnd = shore + OutToSea;

        // So low that a gondola's floor passes a step above the planks
        Hub = new Vector3(X + 8.5f, DeckRow + 1 + FerrisWheel.FloorUnderPivot + 0.25f + WheelRadius, SeaEnd - 40 + 0.5f);

        Bounds = new Box(X - PlatformHalf, 8, StreetEnd + 1, X + PlatformHalf, DeckRow + 44, SeaEnd);
    }

    protected override bool Reaches(int x, int z) => Covers(x, z);

    public override bool Covers(int x, int z)
    {
        if (z <= StreetEnd || z > SeaEnd) return false;

        int across = Math.Abs(x - X);
        return across <= (z < LandEnd ? PromenadeHalf + 2 : HalfOf(z) + 2);
    }

    public override CityStart? Start => new CityStart(new Vector3(X + 0.5f, DeckRow + 1, LandEnd + 8.5f), "At the head of the pier")
    {
        LookAt = Hub - Vector3.UnitY * 8f,
    };

    private int HalfOf(int z) => z >= SeaEnd - PlatformLong ? PlatformHalf : HalfWide;

    public override byte? BlockAt(int x, int y, int z)
    {
        int across = Math.Abs(x - X);

        // The promenade: the slope as it is, paved
        if (z < LandEnd) return across <= PromenadeHalf && y == GroundAt(x, z) - 1 ? _materials.Concrete : null;

        int half = HalfOf(z);
        if (across > half) return null;

        int up = y - DeckRow;

        if (up == 0) return (z & 3) == 0 ? _materials.PlanksDark : _materials.Planks;

        if (up < 0)
        {
            // Piles under the edges and down the middle, into the sand or the sea floor
            bool pile = z % 8 == 0 && (across == half - 1 || (x - X) % 8 == 0);
            return pile && y >= GroundAt(x, z) - 2 ? _materials.PlanksDark : null;
        }

        return OnDeck(x, z, across, half, up);
    }

    /// <summary>What stands on the planks: the rail and the lamps, the arch, the booths, and on the platform the carousel and the frames of the wheel</summary>
    private byte? OnDeck(int x, int z, int across, int half, int up)
    {
        bool landward = z == SeaEnd - PlatformLong && across > HalfWide;
        bool rim = across == half || z == SeaEnd || landward;

        if (rim)
        {
            if (up == 1) return _materials.PlanksDark;

            // A lamp every sixteen metres along both sides
            bool lamp = across == half && z % 16 == 8;
            if (lamp && up <= 4) return _materials.Steel;
            if (lamp && up == 5) return _materials.Lamp;
        }

        if (Arch(x, z, across, up) is { } arch) return arch;
        if (z < SeaEnd - PlatformLong) return Booth(x, z, up);

        return WheelFrame(x, z, up) ?? Carousel(x, z, up);
    }

    /// <summary>The way in: two white posts and a striped board across them</summary>
    private byte? Arch(int x, int z, int across, int up)
    {
        if (z != LandEnd + 2 || up > 11) return null;
        if (across == HalfWide) return _materials.SignWhite;

        return up >= 9 ? ((x - X + 64) / 2 & 1) == 0 ? _materials.Awnings[2] : _materials.SignWhite : null;
    }

    /// <summary>A row of booths along the west rail: three walls, a counter towards the deck and a striped roof that reaches out over it</summary>
    private byte? Booth(int x, int z, int up)
    {
        int from = z - (LandEnd + BoothsFrom);
        if (from < 0 || z > SeaEnd - PlatformLong - 12) return null;

        int along = from % BoothPitch;
        int deep = x - (X - HalfWide + 1);
        if (along >= BoothLong || deep < 0 || deep > 4 || up > 4) return null;

        int booth = from / BoothPitch;

        if (up == 4) return ((z + booth) & 1) == 0 ? _materials.Awnings[booth % _materials.Awnings.Length] : _materials.SignWhite;
        if (deep == 4) return null;

        bool wall = deep == 0 || along == 0 || along == BoothLong - 1;
        if (wall) return _materials.Stucco[1 + booth % (_materials.Stucco.Length - 1)];

        return deep == 3 && up == 1 ? _materials.Planks : null;
    }

    /// <summary>The two frames the wheel hangs between: on each side of it two legs that meet at the axle</summary>
    private byte? WheelFrame(int x, int z, int up)
    {
        int hubX = (int)MathF.Floor(Hub.X);
        int hubUp = (int)MathF.Floor(Hub.Y) - DeckRow;
        int side = Math.Abs(z - (int)MathF.Floor(Hub.Z));

        if (side < 3 || side > 4 || up > hubUp) return null;

        // The axle's ends, from each frame to where the wheel's own hub begins
        if (up >= hubUp - 1 && x == hubX) return _materials.Steel;
        if (side != 4) return null;

        float spread = (hubUp - up) * 10f / (hubUp - 1);
        return MathF.Abs(Math.Abs(x - hubX) - spread) < 0.8f ? _materials.Steel : null;
    }

    /// <summary>A carousel under a striped tent roof on eight posts, with white horses round a gilded pole</summary>
    private byte? Carousel(int x, int z, int up)
    {
        const float radius = 7.5f;

        float dx = x - (X - 11);
        float dz = z - (SeaEnd - 18);
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        if (distance > radius) return null;

        if (distance < 0.6f && up <= 9) return _materials.Gallery.Gold;

        float angle = MathF.Atan2(dz, dx) + MathF.PI;
        int twelfth = (int)(angle / MathF.Tau * 12f);

        if (up >= 5 && up <= 9)
        {
            // The tent: a cone, a shell a block and a half thick
            float reach = radius * (1f - (up - 5) / 5f);
            return distance <= reach && distance > reach - 1.6f ? (twelfth & 1) == 0 ? _materials.Awnings[0] : _materials.SignWhite : null;
        }

        bool spoke = MathF.Abs(angle / MathF.Tau * 8f - MathF.Round(angle / MathF.Tau * 8f)) < 0.06f;
        if (distance > 5.6f && distance <= 6.6f && spoke && up <= 4) return _materials.Steel;

        return distance > 3.4f && distance <= 4.4f && (twelfth & 1) == 0 && up == 2 ? _materials.SignWhite : null;
    }
}
