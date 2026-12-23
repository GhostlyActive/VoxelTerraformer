namespace VoxelEngine.World;

/// <summary>Taking loose blocks out of the world: first as a free body of their own, then out of the place they stood in</summary>
public partial class VoxelWorld
{
    /// <summary>
    /// A free body of exactly these blocks, on the world's grid and where they stand, with their
    /// shapes and colours: what <see cref="CopyInside"/> does for a volume, block by block. The
    /// world is left as it is. Null when none of them is loaded and solid.
    /// </summary>
    public VoxelBody? CopyOut(CellSet blocks, string name)
    {
        var parts = new Dictionary<(int X, int Y, int Z), VoxelBody.Part>();
        var shaped = new List<VoxelBody.ShapedVoxel>();

        foreach ((int X, int Y, int Z) cube in blocks.Cubes)
        {
            if (!TryGetSlab(cube, out Chunk? chunk)) continue;

            byte[]? slab = chunk.SlabBlocks(cube.Y, out byte uniform);
            bool shapes = chunk.RefinementCount > 0;
            byte[]? copy = null;

            blocks.ForEachIn(cube, (x, y, z, at) =>
            {
                byte id = slab != null ? slab[at] : uniform;
                if (!BlockRegistry.IsSolid(id)) return;

                (copy ??= new byte[SlabVolume])[at] = id;

                if (shapes && chunk.TryGetRefinement(x & (Chunk.Size - 1), y, z & (Chunk.Size - 1), Height, out byte[] field))
                    shaped.Add(new VoxelBody.ShapedVoxel(x, y, z, field));
            });

            if (copy != null) parts[cube] = new VoxelBody.Part(copy, BlockRegistry.Air);
        }

        return VoxelBody.FromParts(name, parts, shaped, source: null);
    }

    /// <summary>
    /// Takes these blocks out of the world, shapes and all, and has their columns meshed again.
    /// What is returned holds every slab it touched as it was: <see cref="Restore"/> puts them
    /// back.
    /// </summary>
    public KeptSlabs Clear(CellSet blocks)
    {
        var kept = new KeptSlabs { WorldGeneration = _worldGeneration };
        var touched = new Dictionary<ChunkCoord, (int Low, int High)>();

        foreach ((int X, int Y, int Z) cube in blocks.Cubes)
        {
            if (!TryGetSlab(cube, out Chunk? chunk)) continue;

            Chunk.SlabState state = chunk.KeepSlab(cube.Y);
            kept.Slabs.Add((chunk.Coord, state));
            kept.MemoryBytes += state.Bytes;

            int low = int.MaxValue;
            int high = int.MinValue;

            blocks.ForEachIn(cube, (x, y, z, _) =>
            {
                chunk.SetLocal(x & (Chunk.Size - 1), y, z & (Chunk.Size - 1), BlockRegistry.Air, Height);

                low = Math.Min(low, y);
                high = Math.Max(high, y);
            });

            chunk.CompactSlab(cube.Y);

            touched[chunk.Coord] = touched.TryGetValue(chunk.Coord, out var range)
                ? (Math.Min(range.Low, low), Math.Max(range.High, high))
                : (low, high);
        }

        MeshAgain(touched);
        return kept;
    }

    /// <summary>The loaded chunk a cube of a <see cref="CellSet"/> lies in, as one of its slabs; a cube is a chunk wide and a slab high</summary>
    private bool TryGetSlab((int X, int Y, int Z) cube, out Chunk chunk)
    {
        chunk = null!;

        return cube.Y >= 0 && cube.Y < Height / Chunk.SlabHeight &&
               _chunks.TryGetValue(new ChunkCoord(cube.X, cube.Z), out chunk!);
    }
}
