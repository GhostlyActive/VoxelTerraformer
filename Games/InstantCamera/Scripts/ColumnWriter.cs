using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>Writes the blocks of one column of a chunk that is being generated; rows outside the world are left out</summary>
internal readonly struct ColumnWriter
{
    private readonly byte[] _blocks;
    private readonly int _localX;
    private readonly int _localZ;

    public int Height { get; }

    public ColumnWriter(byte[] blocks, int localX, int localZ, int height)
    {
        _blocks = blocks;
        _localX = localX;
        _localZ = localZ;
        Height = height;
    }

    public void Set(int y, byte id)
    {
        if ((uint)y < (uint)Height) _blocks[Chunk.Index(_localX, y, _localZ)] = id;
    }

    /// <summary>Rows from <paramref name="from"/> up to, not including, <paramref name="to"/></summary>
    public void Fill(int from, int to, byte id)
    {
        int end = Math.Min(to, Height);
        for (int y = Math.Max(from, 0); y < end; y++)
            _blocks[Chunk.Index(_localX, y, _localZ)] = id;
    }
}
