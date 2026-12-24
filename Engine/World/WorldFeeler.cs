using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace VoxelEngine.World;

/// <summary>
/// Asks the world whether it is solid at points that lie close together, or how far below them
/// it is, as a body does that feels for the ground with its whole underside, thousands of
/// points at a time. The chunk of the last answer is kept, so the next point as a rule costs
/// no lookup of it.
/// </summary>
public sealed class WorldFeeler
{
    private const int ChunkShift = 5;
    private const int ChunkMask = Chunk.Size - 1;

    private readonly VoxelWorld _world;
    private Chunk? _chunk;
    private int _chunkX = int.MinValue;
    private int _chunkZ = int.MinValue;
    private bool _shapes;

    public WorldFeeler(VoxelWorld world) => _world = world;

    /// <summary>Forgets the chunk it holds on to; call it once chunks may have come or gone, or been cut</summary>
    public void LookAfresh()
    {
        _chunk = null;
        _chunkX = _chunkZ = int.MinValue;
    }

    /// <summary>Solid at a point, down to the cells of a cut block. Where nothing is loaded, nothing is solid.</summary>
    public bool SolidAt(Vector3 point)
    {
        int y = (int)MathF.Floor(point.Y);
        if (y < 0 || y >= _world.Height) return false;

        int x = (int)MathF.Floor(point.X);
        int z = (int)MathF.Floor(point.Z);

        if (!HoldChunkOf(x, z)) return false;

        (int localX, int localZ) = (x & ChunkMask, z & ChunkMask);
        if (!BlockRegistry.IsSolid(_chunk.GetLocal(localX, y, localZ, _world.Height))) return false;
        if (!_shapes || !_chunk.TryGetRefinement(localX, y, localZ, _world.Height, out byte[] field)) return true;

        return SubVoxels.IsSolid(field,
            Math.Min((int)((point.X - x) * SubVoxels.Divisions), SubVoxels.LowMask),
            Math.Min((int)((point.Y - y) * SubVoxels.Divisions), SubVoxels.LowMask),
            Math.Min((int)((point.Z - z) * SubVoxels.Divisions), SubVoxels.LowMask));
    }

    /// <summary>
    /// How many metres straight down from a point the first solid lies, down to the cells of a
    /// cut block: 0 for a point that is in something solid, infinity when nothing solid lies
    /// within <paramref name="within"/> metres. The answer <see cref="SolidAt"/> would give
    /// asked all the way down, but for a block at a time, and a slab of nothing but air is
    /// passed in one step: a body that falls a hundred metres asks this once, not at every
    /// hand's breadth of the way.
    /// </summary>
    public float SolidBelow(Vector3 point, float within)
    {
        int x = (int)MathF.Floor(point.X);
        int z = (int)MathF.Floor(point.Z);

        if (!HoldChunkOf(x, z)) return float.PositiveInfinity;

        // Down to the block whose top is as far below as was asked, and no further
        int first = (int)MathF.Floor(point.Y);
        int lowest = Math.Max(0, (int)MathF.Ceiling(point.Y - within) - 1);
        (int localX, int localZ) = (x & ChunkMask, z & ChunkMask);

        for (int y = Math.Min(first, _world.Height - 1); y >= lowest;)
        {
            int slab = y / Chunk.SlabHeight;
            byte[]? blocks = _chunk.SlabBlocks(slab, out byte uniform);

            if (blocks == null && !BlockRegistry.IsSolid(uniform))
            {
                y = slab * Chunk.SlabHeight - 1;
                continue;
            }

            int block = blocks == null ? uniform : blocks[localX + Chunk.Size * (localZ + Chunk.Size * (y - slab * Chunk.SlabHeight))];

            if (!BlockRegistry.IsSolid(block))
            {
                y--;
                continue;
            }

            float surface = y + 1;

            if (_shapes && _chunk.TryGetRefinement(localX, y, localZ, _world.Height, out byte[] field))
            {
                int cellX = Math.Min((int)((point.X - x) * SubVoxels.Divisions), SubVoxels.LowMask);
                int cellZ = Math.Min((int)((point.Z - z) * SubVoxels.Divisions), SubVoxels.LowMask);

                // In the block the point is in, from its own cell down; in one below, from the top
                int cell = y == first ? Math.Min((int)((point.Y - y) * SubVoxels.Divisions), SubVoxels.LowMask) : SubVoxels.LowMask;
                while (cell >= 0 && !SubVoxels.IsSolid(field, cellX, cell, cellZ)) cell--;

                if (cell < 0)
                {
                    y--;
                    continue;
                }

                surface = y + (cell + 1) * SubVoxels.CellSize;
            }

            float below = MathF.Max(0f, point.Y - surface);
            return below <= within ? below : float.PositiveInfinity;
        }

        return float.PositiveInfinity;
    }

    /// <summary>Holds on to the chunk a column of blocks lies in; false where none is loaded</summary>
    [MemberNotNullWhen(true, nameof(_chunk))]
    private bool HoldChunkOf(int x, int z)
    {
        int chunkX = x >> ChunkShift;
        int chunkZ = z >> ChunkShift;

        if (chunkX != _chunkX || chunkZ != _chunkZ)
        {
            _chunkX = chunkX;
            _chunkZ = chunkZ;
            _chunk = _world.TryGetChunk(new ChunkCoord(chunkX, chunkZ), out Chunk loaded) ? loaded : null;
            _shapes = _chunk is { RefinementCount: > 0 };
        }

        return _chunk != null;
    }
}
