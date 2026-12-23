using System.Numerics;

namespace VoxelEngine.World;

/// <summary>
/// Asks the world whether it is solid at points that lie close together, as a body does that
/// feels for the ground with its whole underside, thousands of points a frame. The chunk of
/// the last answer is kept, so the next point as a rule costs no lookup of it.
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
        int chunkX = x >> ChunkShift;
        int chunkZ = z >> ChunkShift;

        if (chunkX != _chunkX || chunkZ != _chunkZ)
        {
            _chunkX = chunkX;
            _chunkZ = chunkZ;
            _chunk = _world.TryGetChunk(new ChunkCoord(chunkX, chunkZ), out Chunk loaded) ? loaded : null;
            _shapes = _chunk is { RefinementCount: > 0 };
        }

        if (_chunk == null) return false;

        (int localX, int localZ) = (x & ChunkMask, z & ChunkMask);
        if (!BlockRegistry.IsSolid(_chunk.GetLocal(localX, y, localZ, _world.Height))) return false;
        if (!_shapes || !_chunk.TryGetRefinement(localX, y, localZ, _world.Height, out byte[] field)) return true;

        return SubVoxels.IsSolid(field,
            Math.Min((int)((point.X - x) * SubVoxels.Divisions), SubVoxels.LowMask),
            Math.Min((int)((point.Y - y) * SubVoxels.Divisions), SubVoxels.LowMask),
            Math.Min((int)((point.Z - z) * SubVoxels.Divisions), SubVoxels.LowMask));
    }
}
