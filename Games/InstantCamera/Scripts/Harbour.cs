using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The harbour on the south shore, east of the pier: a quay of concrete built out over the
/// beach and into the water, a yard of containers stacked in rows, three gantry cranes on the
/// quay's edge, and under their booms a container ship made fast, loaded up to the bridge.
/// </summary>
internal sealed class Harbour : Landmark
{
    public const int West = 660;
    public const int East = 940;

    /// <summary>The first row of water in front of the quay</summary>
    public const int Front = 1300;

    /// <summary>The first free row above the quay: three metres over the water, level with the foot of the slope behind the beach</summary>
    public const int Level = CityTerrain.SeaLevel + 3;

    private const int ContainerLong = 12;
    private const int ContainerSide = 3;

    /// <summary>The stacks in the yard: two bands of five rows with a lane between, this far behind the quay's edge</summary>
    private const int StacksFrom = -58;
    private const int StackRows = 5;
    private const int Lane = 5;
    private const int MastsAt = -64;

    private static readonly int[] Cranes = { 748, 800, 852 };
    private const int BoomBack = -30;
    private const int BoomOut = 36;
    private const int TrolleyAt = 14;

    /// <summary>The ship: where its stern is, how long it is, half its beam, the row of its keel line, and how deep it lies</summary>
    public const int ShipWest = 728;
    public const int ShipLong = 144;
    public const int ShipHalf = 11;
    public const int ShipMiddle = Front + 3 + ShipHalf;
    public const int Draught = 4;

    /// <summary>Rows of hull above the water; the top one is the deck</summary>
    private const int Freeboard = 8;
    private const int Bow = 36;
    public const string ShipName = "VOXELES";

    private readonly CityMaterials _materials;
    private readonly byte[] _colours;
    private readonly byte _paint;

    public override Box Bounds { get; }

    public Harbour(CityMaterials materials)
    {
        _materials = materials;
        _paint = materials.Awnings[0];
        _colours = new[]
        {
            materials.Awnings[0], materials.Awnings[2], materials.Awnings[1], materials.Rust,
            materials.ShopWalls[4], materials.Awnings[3], materials.TowerFrame[0], materials.Tiles,
        };

        int north = Front;
        for (int x = West; x <= East; x += 4)
            north = Math.Min(north, CityTerrain.SouthShore(x) - (int)CityTerrain.BeachWidth - 1);

        Bounds = new Box(West, CityTerrain.SeaLevel - 11, north, East, Level + 51, Front + BoomOut);
    }

    /// <summary>The quay stands on the beach and in the water in front of it, from side to side of the harbour</summary>
    private static bool InYard(int x, int z)
        => x >= West && x <= East && z < Front && LandAt(x, z).Sea > -CityTerrain.BeachWidth;

    protected override bool Reaches(int x, int z) => z >= Front || InYard(x, z);

    public override bool Covers(int x, int z)
        => Bounds.Holds(x, z) &&
           (InYard(x, z) || (z >= Front && z <= ShipMiddle + ShipHalf + 2 && x >= ShipWest - 2 && x <= ShipWest + ShipLong + 2));

    public override CityStart? Start => new CityStart(new Vector3(ShipWest - 15.5f, Level, Front - 9.5f), "On the quay of the harbour")
    {
        LookAt = new Vector3(Cranes[1], Level + 24f, Front + 4f),
    };

    public override byte? BlockAt(int x, int y, int z)
    {
        int up = y - Level;
        if (z >= Front) return Afloat(x - ShipWest, z - ShipMiddle, y - CityTerrain.SeaLevel) ?? CraneAt(x, z, up);

        if (up < 0)
        {
            if (y < GroundAt(x, z)) return null;

            // Fenders down the quay's face, and a yellow line a step back from its edge
            if (z == Front - 1 && up < -1 && x % 6 == 0) return _materials.Steel;
            return up == -1 && z == Front - 3 ? _materials.CentreLine : _materials.Concrete;
        }

        return CraneAt(x, z, up) ?? Stack(x - West, z - Front, up) ?? Furniture(x - West, z - Front, up);
    }

    /// <summary>The containers of the yard: every stack as high as chance has it, every box its own colour</summary>
    private byte? Stack(int along, int back, int up)
    {
        int from = back - StacksFrom;
        int band = StackRows * ContainerSide;
        if (from < 0 || from >= 2 * band + Lane || (from >= band && from < band + Lane)) return null;

        int row = from < band ? from / ContainerSide : StackRows + (from - band - Lane) / ContainerSide;
        int cell = along / (ContainerLong + 1);
        bool gap = along % (ContainerLong + 1) == ContainerLong;
        bool whole = cell * (ContainerLong + 1) >= 4 && cell * (ContainerLong + 1) + ContainerLong <= East - West - 4;

        // Every sixth stack is left out: the lanes the trucks take through the yard
        if (gap || !whole || cell % 6 == 5) return null;

        int level = up / ContainerSide;
        if (level >= CityHash.Range(CityHash.Mix(cell, row, 991), 0, 0, 4)) return null;

        return CityHash.Pick(CityHash.Mix(cell, row, level, 992), 0, _colours);
    }

    /// <summary>Bollards along the quay's edge, and behind the stacks a row of masts with lamps</summary>
    private byte? Furniture(int along, int back, int up)
    {
        if (back == -2 && up == 0 && along % 12 == 6) return _materials.Steel;

        int fromMast = along % 70 - 35;
        if (up == 22 && Math.Abs(fromMast) <= 1 && Math.Abs(back - MastsAt) <= 1) return _materials.Lamp;

        return fromMast == 0 && back == MastsAt && up < 22 ? _materials.Steel : null;
    }

    private byte? CraneAt(int x, int z, int up)
    {
        for (int index = 0; index < Cranes.Length; index++)
        {
            int along = x - Cranes[index];
            if (Math.Abs(along) <= 10) return Crane(along, z - Front, up, index);
        }

        return null;
    }

    /// <summary>
    /// A gantry crane, seen from the middle of its foot on the quay's edge: four legs on sills,
    /// tied halfway up and at the top; on them the boom, out over the ship and back over the
    /// yard, with the machinery house on its landward end; over the waterside legs a mast, and
    /// stays from its top to both ends of the boom; and under the boom the trolley with its cab
    /// and what hangs from it.
    /// </summary>
    private byte? Crane(int along, int out_, int up, int index)
    {
        if (up < 0) return null;

        int side = Math.Abs(along);
        bool frame = side is 7 or 8;
        bool leg = out_ is -4 or -3 or -22 or -21;

        if (leg && frame && up <= 33) return _paint;
        if (leg && up <= 1) return _materials.Steel;

        bool ring = (frame && out_ >= -22 && out_ <= -3) || (leg && side <= 8);
        if (ring && up is 13 or 14 or 32 or 33) return _paint;
        if (side == 8 && up > 14 && up < 32 && out_ == -22 + (up - 14) * 19 / 18) return _paint;

        if (out_ >= BoomBack && out_ <= BoomOut)
        {
            if (side == 3 && up is 34 or 35) return _paint;
            if (side < 3 && up == 35 && (out_ - BoomBack) % 6 == 0) return _paint;
        }

        if (side <= 5 && out_ >= -20 && out_ <= -8 && up >= 36 && up <= 40)
            return up == 38 && side == 5 && out_ % 2 == 0 ? _materials.Window : _materials.SignWhite;

        if (side == 3)
        {
            if (OnLine(out_, up, -3, 36, -8, 50) || OnLine(out_, up, -22, 36, -8, 50)) return _paint;
            if (OnLine(out_, up, -8, 50, BoomOut, 36) || OnLine(out_, up, -8, 50, BoomBack, 36)) return _materials.Steel;
        }

        return Trolley(along, out_, up, index);
    }

    /// <summary>The trolley under the boom, the driver's cab beside it, the spreader on its cables, and on two of the cranes a container on the spreader</summary>
    private byte? Trolley(int along, int out_, int up, int index)
    {
        if (Math.Abs(out_ - TrolleyAt) <= 2 && Math.Abs(along) <= 3 && up is 32 or 33) return _materials.Steel;

        if (along is >= -2 and <= 0 && out_ >= TrolleyAt - 5 && out_ <= TrolleyAt - 3 && up >= 29 && up <= 31)
            return up == 30 ? _materials.Window : _materials.SignWhite;

        int? load = index == 0 ? 22 : index == 2 ? 25 : null;
        int spreader = load is { } carried ? carried + ContainerSide : 28;
        bool under = Math.Abs(out_ - TrolleyAt) <= 1 && along >= -6 && along <= 5;

        if (under && up == spreader) return _materials.CentreLine;
        if (under && load is { } lowest && up >= lowest && up < spreader) return _colours[(index + 1) % _colours.Length];

        return along is -5 or 4 && out_ == TrolleyAt && up > spreader && up < 32 ? _materials.Steel : null;
    }

    private static bool OnLine(int out_, int up, int fromOut, int fromUp, int toOut, int toUp)
    {
        float runOut = toOut - fromOut;
        float runUp = toUp - fromUp;
        float along = Math.Clamp(((out_ - fromOut) * runOut + (up - fromUp) * runUp) / (runOut * runOut + runUp * runUp), 0f, 1f);
        float offOut = out_ - (fromOut + along * runOut);
        float offUp = up - (fromUp + along * runUp);

        return offOut * offOut + offUp * offUp <= 0.36f;
    }

    /// <summary>
    /// The ship, seen from the stern on its centre line at the water: <paramref name="along"/>
    /// runs to the bow, <paramref name="across"/> to starboard, and <paramref name="high"/> up
    /// from the first row above the water
    /// </summary>
    private byte? Afloat(int along, int across, int high)
    {
        if (along < 0 || along >= ShipLong || Math.Abs(across) > ShipHalf + 1) return null;
        if (high < Freeboard) return Hull(along, across, high);

        int above = high - Freeboard;
        return House(along, across, above) ?? Rigging(along, across, above) ?? Cargo(along, across, above);
    }

    /// <summary>Half the hull's width at a frame: full amidships, drawn in to a point at the bow, a little at the stern, and towards the keel</summary>
    private static int HalfBeam(int along, int high)
    {
        float half = ShipHalf;

        if (along >= ShipLong - Bow)
        {
            float forward = (along - (ShipLong - Bow) + 1) / (float)Bow;
            half *= 1f - forward * forward;
        }
        else if (along < 6)
        {
            half -= (6 - along) * 0.6f;
        }

        if (high < -1) half -= -1 - high;
        return (int)MathF.Round(half);
    }

    private static bool InHull(int along, int across, int high)
        => along >= 0 && along < ShipLong && high >= -Draught && high < Freeboard && Math.Abs(across) <= HalfBeam(along, high);

    /// <summary>A shell one block thick and empty inside, where the water has to be taken out again</summary>
    private byte? Hull(int along, int across, int high)
    {
        if (!InHull(along, across, high)) return null;

        bool inside =
            InHull(along - 1, across, high) && InHull(along + 1, across, high) &&
            InHull(along, across - 1, high) && InHull(along, across + 1, high) &&
            InHull(along, across, high - 1) && InHull(along, across, high + 1);
        if (inside) return BlockRegistry.Air;

        if (high < 0) return _materials.Tiles;
        if (high == Freeboard - 1) return _materials.Machinery;

        return Math.Abs(across) == ShipHalf && Lettered(along, across > 0, high) ? _materials.SignWhite : _materials.Steel;
    }

    /// <summary>The ship's name on both bows, readable from either side: on the side that looks north it runs the other way</summary>
    private static bool Lettered(int along, bool starboard, int high)
    {
        int length = ShipName.Length * (BlockFont.Width + 1) - 1;
        int from = ShipLong - Bow - 6 - length;
        int at = starboard ? along - from : from + length - 1 - along;
        if (at < 0 || at >= length) return false;

        return BlockFont.Dot(ShipName[at / (BlockFont.Width + 1)], at % (BlockFont.Width + 1), BlockFont.Height - 1 - high);
    }

    /// <summary>The house at the stern: five decks with a band of windows each, and on top the bridge, reaching out past the ship's sides</summary>
    private byte? House(int along, int across, int above)
    {
        const int from = 10;
        const int to = 26;
        const int top = 14;

        bool bridge = above >= 12 && along >= 22;
        int reach = bridge ? ShipHalf + 1 : 9;
        if (along < from || along > to || Math.Abs(across) > reach || above > top) return null;

        bool skin = along == from || along == to || Math.Abs(across) == reach || above == top;
        if (!skin) return above % 3 == 2 ? _materials.SignWhite : BlockRegistry.Air;

        return above % 3 == 1 && above < top ? _materials.Window : _materials.SignWhite;
    }

    /// <summary>The funnel behind the house, and a mast on the forecastle</summary>
    private byte? Rigging(int along, int across, int above)
    {
        if (along is >= 4 and <= 7 && Math.Abs(across) <= 2 && above <= 17) return above >= 15 ? _materials.Steel : _paint;

        int mast = ShipLong - 14;
        if (along == mast && above <= 11 && (across == 0 || (above == 10 && Math.Abs(across) <= 2))) return _materials.Steel;

        return null;
    }

    /// <summary>Containers on deck, six across in five bays, between two and five high</summary>
    private byte? Cargo(int along, int across, int above)
    {
        const int from = 32;
        const int bays = 5;

        int fore = along - from;
        int row = across + 3 * ContainerSide;
        if (fore < 0 || row < 0 || row >= 6 * ContainerSide) return null;

        int bay = fore / (ContainerLong + 1);
        if (bay >= bays || fore % (ContainerLong + 1) == ContainerLong) return null;

        int level = above / ContainerSide;
        if (level >= CityHash.Range(CityHash.Mix(bay, row / ContainerSide, 7001), 0, 2, 5)) return null;

        return CityHash.Pick(CityHash.Mix(bay, row / ContainerSide, level, 7002), 0, _colours);
    }
}
