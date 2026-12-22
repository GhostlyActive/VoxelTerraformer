using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The river: not much of one. A channel of concrete down the east side of downtown, as wide
/// as a city block, with sloping banks, a flat bed, and in the middle of the bed a groove
/// with what water there is. It comes out of two culverts under the northernmost boulevard,
/// every street that meets it crosses on a bridge of three arches, and south of the city it
/// goes down with the land, always a little under it, through the slope and the beach into
/// the sea.
/// </summary>
internal sealed class River : Landmark
{
    /// <summary>Rows from the bed up to the streets</summary>
    private const int Depth = 8;

    /// <summary>Level ground between the sidewalk and the top of the bank</summary>
    private const int Rim = 2;

    private const int GrooveHalf = 3;

    /// <summary>South of the city, where the land falls to the sea, the bed stays this many rows under it</summary>
    private const int UnderTheLand = 2;

    /// <summary>A bridge's two piers, from the middle of the river, and how far its arches rise</summary>
    private const int PierFrom = 12;
    private const int PierTo = 15;
    private const int ArchRise = 5;

    private readonly CityMaterials _materials;
    private readonly float _middle;
    private readonly int _half;
    private readonly int _north;

    /// <summary>The first free row above the bed, for every row of the river from north to south</summary>
    private readonly int[] _bed;

    public override Box Bounds { get; }

    public River(CityMaterials materials)
    {
        _materials = materials;

        CityBlock head = CityGrid.Block(CityPlan.RiverBlockX, CityPlan.RiverHeadBlockZ);
        _middle = (head.MinX + head.MaxX) * 0.5f;
        _half = head.Width / 2;
        _north = head.MinZ;

        int shore = CityTerrain.SouthShore((int)_middle);
        Bounds = new Box(head.MinX, CityTerrain.SeaLevel - 2, _north, head.MaxX - 1, CityTerrain.CityLevel + 5, shore + 6);

        // Level under the city; then down with the land along its middle, never up again, and no lower than the sea
        _bed = new int[Bounds.MaxZ - _north + 1];
        int bed = CityTerrain.CityLevel - Depth;

        for (int z = _north; z <= Bounds.MaxZ; z++)
        {
            bed = Math.Max(CityTerrain.SeaLevel, Math.Min(bed, CityTerrain.Sample((int)_middle, z).Ground - UnderTheLand));
            _bed[z - _north] = bed;
        }
    }

    /// <summary>The first free row above the bed</summary>
    public int BedAt(int z) => _bed[Math.Clamp(z - _north, 0, _bed.Length - 1)];

    public override CityStart? Start
    {
        get
        {
            // Between two bridges, looking at the one the boulevard crosses on
            int bridge = CityGrid.LineZ(3);

            return new CityStart(new Vector3(_middle + 12.5f, CityTerrain.CityLevel - Depth, bridge - 70.5f), "Down in the river bed")
            {
                LookAt = new Vector3(_middle, CityTerrain.CityLevel - 3f, bridge),
            };
        }
    }

    /// <summary>The first free row of the channel this far from its middle, or no row at all on the rim</summary>
    private int Channel(float fromMiddle, int bed)
    {
        float bank = _half - Rim - Depth;
        if (fromMiddle >= _half - Rim) return int.MaxValue;

        return fromMiddle < bank ? bed : bed + (int)(fromMiddle - bank) + 1;
    }

    public override byte? BlockAt(int x, int y, int z)
    {
        LandSample land = LandAt(x, z);
        float fromMiddle = MathF.Abs(x + 0.5f - _middle);
        int bed = BedAt(z);
        int channel = Channel(fromMiddle, bed);
        bool groove = fromMiddle < GrooveHalf;

        if (land.IsPlain && CityGrid.PavementAt(x, z) != Pavement.None) return Bridge(x, y, z, fromMiddle, channel, groove);
        if (z == _north) return HeadWall(fromMiddle, y, bed);

        // Where the land lies lower than the channel would, it is left as it is; the floor of the sea always does
        return channel < land.Ground ? Lining(y, channel, groove) : null;
    }

    /// <summary>Everything above the channel's surface cut away, the surface itself concrete, and in the groove a row of water</summary>
    private byte? Lining(int y, int channel, bool groove)
    {
        if (y >= channel) return BlockRegistry.Air;
        if (groove) return y == channel - 1 ? _materials.Sea : y == channel - 2 ? _materials.Concrete : null;

        return y == channel - 1 ? _materials.Concrete : null;
    }

    /// <summary>Where the river begins: a wall across the channel, and in it the two culverts it comes out of</summary>
    private byte? HeadWall(float fromMiddle, int y, int bed)
    {
        if (fromMiddle >= _half - Rim || y >= CityTerrain.CityLevel || y < bed - 1) return null;

        bool culvert = y >= bed && y < bed + 3 && fromMiddle is >= 7f and < 11f;
        return culvert ? _materials.Window : _materials.Concrete;
    }

    /// <summary>
    /// A street over the river. The street itself is the city's; under it a deck, two piers
    /// in the bed, an arch between them and one from each to its bank, and along both
    /// sidewalks a parapet with lamps.
    /// </summary>
    private byte? Bridge(int x, int y, int z, float fromMiddle, int channel, bool groove)
    {
        int street = CityTerrain.CityLevel - 1;

        if (y > street)
        {
            bool edge = CityGrid.PavementAt(x, z - 1) == Pavement.None || CityGrid.PavementAt(x, z + 1) == Pavement.None;
            if (!edge || fromMiddle >= _half - Rim) return null;

            int up = y - street;
            if (up == 1) return _materials.Concrete;

            // The bridge has lamps of its own, and none of the street's among them
            bool post = (int)fromMiddle % 12 == 6;
            return post && up <= 4 ? _materials.Steel : post && up == 5 ? _materials.Lamp : BlockRegistry.Air;
        }

        // Solid ground under the street on the rim; in the channel the bed and the banks run on under the bridge
        if (y == street || channel == int.MaxValue) return null;
        if (y < channel) return Lining(y, channel, groove);
        if (fromMiddle >= PierFrom && fromMiddle < PierTo) return _materials.Concrete;

        // An arch is nowhere higher than the row under the street: at its crown that row is all there is of the deck
        float middleOfSpan = fromMiddle < PierFrom ? 0f : (PierTo + _half - Rim) * 0.5f;
        float halfSpan = fromMiddle < PierFrom ? PierFrom : (_half - Rim - PierTo) * 0.5f;
        float off = (fromMiddle - middleOfSpan) / halfSpan;
        float soffit = street - 1 - ArchRise + ArchRise * MathF.Sqrt(MathF.Max(0f, 1f - off * off));

        return y + 0.5f >= soffit ? _materials.Concrete : BlockRegistry.Air;
    }
}
