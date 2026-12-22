using VoxelEngine.Rendering;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>A box of the world in whole blocks; both ends are inside it</summary>
internal readonly record struct Box(int MinX, int MinY, int MinZ, int MaxX, int MaxY, int MaxZ)
{
    public bool Holds(int x, int z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
}

/// <summary>
/// Something that stands at one fixed place in the world, which neither the lie of the land
/// nor the street grid makes by itself: the lettering on the hill, the observatory, the pier.
/// A landmark is asked block by block what it makes of the box it stands in, so, like the rest
/// of the city, every chunk builds its own part of it without knowing about the others.
/// </summary>
internal abstract class Landmark
{
    /// <summary>The box nothing of the landmark reaches out of</summary>
    public abstract Box Bounds { get; }

    /// <summary>
    /// What the landmark makes of a block: a material, air where it clears the land away, or
    /// null where it leaves whatever the land and the city put there
    /// </summary>
    public abstract byte? BlockAt(int x, int y, int z);

    /// <summary>Does the landmark take up this column? Then nothing grows there and nobody starts there by chance.</summary>
    public virtual bool Covers(int x, int z) => Bounds.Holds(x, z);

    /// <summary>Where a game can start at this landmark, with what the player looks at first; null for one that is no place to start</summary>
    public virtual CityStart? Start => null;

    /// <summary>
    /// A light the landmark is flooded with after dark, wider than any lamp's and from higher
    /// than lamps are looked for; null for a landmark its own lamps and windows are enough for
    /// </summary>
    public virtual PointLight? Floodlight => null;

    /// <summary>
    /// Does anything of the landmark stand in this column? Its box may be much wider than it
    /// is, and a column it does not reach is not asked about block by block.
    /// </summary>
    protected virtual bool Reaches(int x, int z) => true;

    [ThreadStatic] private static (int X, int Z, LandSample Land, bool Known) _lastColumn;

    /// <summary>
    /// The land at a column, before anything was built there. A landmark asks this of every
    /// block of a column in turn, and the land is worked out afresh each time it is asked:
    /// the last answer is kept.
    /// </summary>
    protected static LandSample LandAt(int x, int z)
    {
        if (_lastColumn.Known && _lastColumn.X == x && _lastColumn.Z == z) return _lastColumn.Land;

        LandSample land = CityTerrain.Sample(x, z);
        _lastColumn = (x, z, land, true);
        return land;
    }

    /// <summary>The first free row above the land at a column</summary>
    protected static int GroundAt(int x, int z) => LandAt(x, z).Ground;

    /// <summary>Writes the part of the landmark that lies in a chunk</summary>
    public void Stamp(ChunkCoord coord, byte[] blocks, int worldHeight)
    {
        Box bounds = Bounds;
        int originX = coord.X * Chunk.Size;
        int originZ = coord.Z * Chunk.Size;

        int minX = Math.Max(bounds.MinX, originX);
        int maxX = Math.Min(bounds.MaxX, originX + Chunk.Size - 1);
        int minZ = Math.Max(bounds.MinZ, originZ);
        int maxZ = Math.Min(bounds.MaxZ, originZ + Chunk.Size - 1);
        if (minX > maxX || minZ > maxZ) return;

        int minY = Math.Max(bounds.MinY, 0);
        int maxY = Math.Min(bounds.MaxY, worldHeight - 1);

        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            if (!Reaches(x, z)) continue;

            for (int y = minY; y <= maxY; y++)
                if (BlockAt(x, y, z) is { } id)
                    blocks[Chunk.Index(x - originX, y, z - originZ)] = id;
        }
    }
}
