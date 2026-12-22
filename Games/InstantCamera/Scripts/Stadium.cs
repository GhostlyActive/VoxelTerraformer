using System.Numerics;
using VoxelEngine.Rendering;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The stadium, on a block of its own: an oval bowl of stands in three colours round a pitch
/// with its lines and goals, a running track between them, four ways in at ground level, and
/// a mast of floodlights at each corner of the block.
/// </summary>
internal sealed class Stadium : Landmark
{
    private const float HalfWide = 40f;
    private const float HalfLong = 62f;

    /// <summary>Where the grass ends and where the track ends, as shares of the bowl's reach</summary>
    private const float Infield = 0.5f;
    private const float Track = 0.58f;

    /// <summary>Half the pitch from touchline to touchline and from goal to goal</summary>
    private const int PitchHalfWide = 13;
    private const int PitchHalfLong = 22;

    private const int Rows = 18;
    private const int MastHeight = 30;
    private const int MastFromEdge = 4;

    private readonly CityMaterials _materials;
    private readonly CityBlock _block;
    private readonly int _centreX;
    private readonly int _centreZ;

    public override Box Bounds { get; }

    public Stadium(CityMaterials materials)
    {
        _materials = materials;
        _block = CityGrid.Block(CityPlan.StadiumBlockX, CityPlan.StadiumBlockZ);
        _centreX = (_block.MinX + _block.MaxX) / 2;
        _centreZ = (_block.MinZ + _block.MaxZ) / 2;

        int ground = CityTerrain.CityLevel;
        Bounds = new Box(_block.MinX, ground - 1, _block.MinZ, _block.MaxX - 1, ground + MastHeight + 3, _block.MaxZ - 1);
    }

    /// <summary>The bowl and the masts; the corners of the block around them are a plaza like any other</summary>
    public override bool Covers(int x, int z) => Bounds.Holds(x, z) && (Reach(x, z) <= 1.06f || Mast(x, z, 0) != null);

    public override CityStart? Start => new CityStart(new Vector3(_centreX + 0.5f, CityTerrain.CityLevel, _centreZ + 12.5f), "On the pitch of the stadium")
    {
        LookAt = new Vector3(_centreX + 0.5f, CityTerrain.CityLevel + 9f, _centreZ - 58f),
    };

    /// <summary>The floodlights' light on the pitch and the stands, from the middle of the four masts</summary>
    public override PointLight? Floodlight
        => new PointLight(new Vector3(_centreX + 0.5f, CityTerrain.CityLevel + 28f, _centreZ + 0.5f), 80f, new Vector3(1.5f, 1.5f, 1.4f));

    /// <summary>How far out a column is, from 0 at the centre spot to 1 at the outer wall</summary>
    private float Reach(int x, int z)
    {
        float dx = (x + 0.5f - _centreX) / HalfWide;
        float dz = (z + 0.5f - _centreZ) / HalfLong;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    public override byte? BlockAt(int x, int y, int z)
    {
        int up = y - CityTerrain.CityLevel;
        if (up >= 0 && Mast(x, z, up) is { } mast) return mast;

        float reach = Reach(x, z);
        if (reach > 1f) return null;

        int dx = x - _centreX;
        int dz = z - _centreZ;

        if (up < 0) return reach >= Track ? _materials.Concrete : reach >= Infield ? _materials.Tiles : Grass(dx, dz);
        if (reach < Track) return Goal(dx, dz, up);

        // Four ways in, through the stands at the middle of each side
        bool gate = up <= 3 && (dx is >= -2 and <= 1 || dz is >= -2 and <= 1);
        if (gate) return BlockRegistry.Air;

        if (reach > 0.96f) return up <= Rows + 1 ? _materials.Concrete : null;

        int rows = 1 + (int)((reach - Track) / (1f - Track) * Rows);
        if (up >= rows) return null;
        if (up < rows - 1) return _materials.Concrete;

        float turn = (MathF.Atan2((dz + 0.5f) / HalfLong, (dx + 0.5f) / HalfWide) + MathF.PI) / MathF.Tau;
        return _materials.Seats[(int)(turn * 18f) % _materials.Seats.Length];
    }

    /// <summary>The grass and the lines on it: the edge of the pitch, the halfway line, the centre circle and a box at each goal</summary>
    private byte Grass(int dx, int dz)
    {
        int wide = dx >= 0 ? dx : -1 - dx;
        int deep = dz >= 0 ? dz : -1 - dz;
        if (wide > PitchHalfWide || deep > PitchHalfLong) return _materials.Lawn;

        bool edge = wide == PitchHalfWide || deep == PitchHalfLong;
        bool halfway = dz == 0;
        bool circle = MathF.Abs(MathF.Sqrt((dx + 0.5f) * (dx + 0.5f) + (dz + 0.5f) * (dz + 0.5f)) - 5f) < 0.5f;
        bool box = (deep == PitchHalfLong - 7 && wide <= 7) || (wide == 7 && deep > PitchHalfLong - 7);

        return edge || halfway || circle || box ? _materials.RoadPaint : _materials.Lawn;
    }

    /// <summary>A goal on each goal line: two posts and a bar</summary>
    private byte? Goal(int dx, int dz, int up)
    {
        int wide = dx >= 0 ? dx : -1 - dx;
        int deep = dz >= 0 ? dz : -1 - dz;
        if (deep != PitchHalfLong || wide > 3 || up > 3) return null;

        return wide == 3 || up == 3 ? _materials.SignWhite : null;
    }

    /// <summary>A mast near each corner of the block: a post, and on it a bank of lamps</summary>
    private byte? Mast(int x, int z, int up)
    {
        int fromWest = x - _block.MinX;
        int fromNorth = z - _block.MinZ;
        int across = Math.Min(fromWest, _block.Width - 1 - fromWest) - MastFromEdge;
        int along = Math.Min(fromNorth, _block.Length - 1 - fromNorth) - MastFromEdge;

        bool post = across is 0 or 1 && along is 0 or 1;
        if (up < MastHeight) return post ? _materials.Steel : null;

        bool bank = across is >= -1 and <= 2 && along is >= -1 and <= 2;
        return bank && up < MastHeight + 3 ? _materials.Lamp : null;
    }
}
