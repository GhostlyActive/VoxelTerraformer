using Raylib_cs;
using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.Rendering;

namespace VoxelEngine.World;

/// <summary>Copying a region of the world out into a free body, and cutting a region away</summary>
public partial class VoxelWorld
{
    /// <summary>
    /// Copies what lies inside <paramref name="volume"/> into a free body, voxel for voxel: the
    /// body's grid is the world's grid moved and cut down to the slabs that hold something, so
    /// nothing is resampled, and it keeps the colours it had here. Blocks the volume's faces cut
    /// through keep only their inside part, at sub-voxel precision, within
    /// <paramref name="preciseReach"/> metres of the eye; further out each goes whole to the side
    /// its centre is on. Null when nothing solid was inside, or nothing there was loaded.
    /// <paramref name="onFaces"/> is given every voxel of the body that one of the volume's
    /// faces went through, in the body's own grid: where the picture was cut out of the world,
    /// which is where whatever it shows without its footing ends.
    /// </summary>
    public VoxelBody? CopyInside(FrustumVolume volume, string name, float preciseReach = float.PositiveInfinity, CellSet? onFaces = null)
    {
        var parts = new Dictionary<(int X, int Y, int Z), VoxelBody.Part>();
        var shaped = new List<VoxelBody.ShapedVoxel>();

        ForEachSlabIn(volume, (Chunk chunk, ChunkCoord coord, int slab, ref RowCutter rows) =>
        {
            byte[]? blocks = chunk.SlabBlocks(slab, out byte uniform);
            bool shapes = chunk.RefinementCount > 0;
            (int originX, int originY, int originZ) = (coord.X * Chunk.Size, slab * Chunk.SlabHeight, coord.Z * Chunk.Size);

            // Inside as a whole: the slab comes along as it is, and one of nothing but rock stays
            // the single block it was. Deep photographs are mostly such slabs.
            if (rows.Inside && !shapes)
            {
                if (blocks == null) parts[(coord.X, slab, coord.Z)] = new VoxelBody.Part(null, uniform);
                else if (blocks.AsSpan().IndexOfAnyExcept(BlockRegistry.Air) >= 0) parts[(coord.X, slab, coord.Z)] = new VoxelBody.Part((byte[])blocks.Clone(), BlockRegistry.Air);
                return;
            }

            byte[]? copy = null;

            rows.Walk(
                (x, y, z, count) =>
                {
                    int at = SlabOffset(x, y, z);

                    if (blocks == null)
                    {
                        Array.Fill(copy ??= new byte[SlabVolume], uniform, at, count);
                    }
                    else
                    {
                        if (blocks.AsSpan(at, count).IndexOfAnyExcept(BlockRegistry.Air) < 0) return;
                        Array.Copy(blocks, at, copy ??= new byte[SlabVolume], at, count);
                    }

                    if (!shapes) return;

                    for (int i = 0; i < count; i++)
                        if (chunk.TryGetRefinement(x + i, originY + y, z, Height, out byte[] field))
                            shaped.Add(new VoxelBody.ShapedVoxel(originX + x + i, originY + y, originZ + z, field));
                },
                (x, y, z) =>
                {
                    int at = SlabOffset(x, y, z);
                    byte id = blocks != null ? blocks[at] : uniform;
                    if (!BlockRegistry.IsSolid(id)) return;

                    (int worldX, int worldY, int worldZ) = (originX + x, originY + y, originZ + z);
                    byte[]? field = shapes && chunk.TryGetRefinement(x, worldY, z, Height, out byte[] stored) ? stored : null;

                    var center = new Vector3(worldX + 0.5f, worldY + 0.5f, worldZ + 0.5f);
                    if (VolumeCut.WholeBeyondReach(volume, center, preciseReach, out bool inside))
                    {
                        if (!inside) return;
                    }
                    else
                    {
                        field = ClipBlock(field, volume, worldX, worldY, worldZ, keepInside: true);
                        if (SubVoxels.IsEmpty(field)) return;
                        if (SubVoxels.IsFull(field)) field = null;
                    }

                    (copy ??= new byte[SlabVolume])[at] = id;
                    if (field != null) shaped.Add(new VoxelBody.ShapedVoxel(worldX, worldY, worldZ, field));

                    onFaces?.Add(worldX, worldY, worldZ);
                });

            if (copy != null) parts[(coord.X, slab, coord.Z)] = new VoxelBody.Part(copy, BlockRegistry.Air);
        });

        VoxelBody? body = VoxelBody.FromParts(name, parts, shaped, source: null);

        // The body's grid starts at a chunk's and a slab's corner: whole cubes from the world's
        if (body != null) onFaces?.ShiftByCubes(-body.ColorOrigin.X / Chunk.Size, -body.ColorOrigin.Y / Chunk.SlabHeight, -body.ColorOrigin.Z / Chunk.Size);

        return body;
    }

    /// <summary>
    /// Removes everything inside <paramref name="volume"/>, cutting the blocks on its faces at
    /// sub-voxel precision within <paramref name="preciseReach"/> metres of the eye and whole
    /// beyond, the same way <see cref="CopyInside"/> takes them. Returns whether anything changed.
    /// <paramref name="cutThrough"/> is given every solid block a face went through, gone now or
    /// not: where the cut ran, for <see cref="Support"/> to start from.
    /// </summary>
    public bool CarveInside(FrustumVolume volume, float preciseReach = float.PositiveInfinity, CellSet? cutThrough = null)
    {
        var touched = new Dictionary<ChunkCoord, (int Low, int High)>();

        ForEachSlabIn(volume, (Chunk chunk, ChunkCoord coord, int slab, ref RowCutter rows) =>
        {
            (int originX, int originY, int originZ) = (coord.X * Chunk.Size, slab * Chunk.SlabHeight, coord.Z * Chunk.Size);
            int low = int.MaxValue;
            int high = int.MinValue;

            // Inside as a whole: the slab goes in one step
            if (rows.Inside)
            {
                if (chunk.ClearSlab(slab)) (low, high) = (originY, originY + Chunk.SlabHeight - 1);
            }
            else rows.Walk(
                (x, y, z, count) =>
                {
                    if (!chunk.ClearRun(x, originY + y, z, count)) return;

                    low = Math.Min(low, originY + y);
                    high = Math.Max(high, originY + y);
                },
                (x, y, z) =>
                {
                    (int worldX, int worldY, int worldZ) = (originX + x, originY + y, originZ + z);
                    if (!BlockRegistry.IsSolid(chunk.GetLocal(x, worldY, z, Height))) return;

                    cutThrough?.Add(worldX, worldY, worldZ);

                    var center = new Vector3(worldX + 0.5f, worldY + 0.5f, worldZ + 0.5f);
                    bool whole = VolumeCut.WholeBeyondReach(volume, center, preciseReach, out bool inside);
                    if (whole && !inside) return;

                    byte[]? rest = null;
                    if (!whole)
                    {
                        byte[]? field = chunk.TryGetRefinement(x, worldY, z, Height, out byte[] stored) ? stored : null;
                        rest = ClipBlock(field, volume, worldX, worldY, worldZ, keepInside: false);
                    }

                    if (rest == null || SubVoxels.IsEmpty(rest)) chunk.SetLocal(x, worldY, z, BlockRegistry.Air, Height);
                    else chunk.SetRefinement(x, worldY, z, rest, Height); // a full field removes the entry itself

                    low = Math.Min(low, worldY);
                    high = Math.Max(high, worldY);
                });

            if (low > high) return;

            // A slab the carve emptied goes back to costing nothing
            chunk.CompactSlab(slab);

            touched[coord] = touched.TryGetValue(coord, out var range)
                ? (Math.Min(range.Low, low), Math.Max(range.High, high))
                : (low, high);
        });

        MeshAgain(touched);
        return touched.Count > 0;
    }

    /// <summary>
    /// One event per column instead of one per block. The neighbours come along because face
    /// culling and ambient occlusion read one block across the border.
    /// </summary>
    private void MeshAgain(Dictionary<ChunkCoord, (int Low, int High)> touched)
    {
        foreach ((ChunkCoord coord, (int low, int high)) in touched)
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                ChunkDirty?.Invoke(new ChunkCoord(coord.X + dx, coord.Z + dz), low, high, MeshReason.Edit);
    }

    /// <summary>
    /// Slabs of the world as they were at one moment: what <see cref="Keep"/> held on to, for
    /// <see cref="Restore"/> to put back
    /// </summary>
    public sealed class KeptSlabs
    {
        internal readonly List<(ChunkCoord Coord, Chunk.SlabState State)> Slabs = new();
        internal int WorldGeneration;

        /// <summary>Bytes of blocks and shapes held here</summary>
        public long MemoryBytes { get; internal set; }
    }

    /// <summary>
    /// Holds on to everything <see cref="CarveInside"/> can change for <paramref name="volume"/>:
    /// every loaded slab with something solid in it that the volume reaches into, as it is now.
    /// <see cref="Restore"/> puts them back block for block and shape for shape.
    /// </summary>
    public KeptSlabs Keep(FrustumVolume volume)
    {
        var kept = new KeptSlabs { WorldGeneration = _worldGeneration };

        ForEachSlabIn(volume, (Chunk chunk, ChunkCoord coord, int slab, ref RowCutter rows) =>
        {
            Chunk.SlabState state = chunk.KeepSlab(slab);

            kept.Slabs.Add((coord, state));
            kept.MemoryBytes += state.Bytes;
        });

        return kept;
    }

    /// <summary>
    /// Puts the slabs <see cref="Keep"/> held on to back as they were, whatever became of them
    /// since, and has their columns meshed again. A chunk that was unloaded with changes is
    /// put right where it waits. One that was unloaded without any is left alone: it comes back
    /// as it was generated, which is what was kept, unless a save taken in between holds it
    /// changed. After <see cref="LoadWorld"/> nothing happens: that is another world.
    /// </summary>
    public void Restore(KeptSlabs kept)
    {
        if (kept.WorldGeneration != _worldGeneration) return;

        var touched = new Dictionary<ChunkCoord, (int Low, int High)>();

        foreach ((ChunkCoord coord, Chunk.SlabState state) in kept.Slabs)
        {
            bool loaded = _chunks.TryGetValue(coord, out Chunk? chunk);
            if (!loaded && !_keptModified.TryGetValue(coord, out chunk)) continue;

            chunk!.RestoreSlab(state);
            if (!loaded) continue;

            int low = state.Slab * Chunk.SlabHeight;
            int high = low + Chunk.SlabHeight - 1;

            touched[coord] = touched.TryGetValue(coord, out var range)
                ? (Math.Min(range.Low, low), Math.Max(range.High, high))
                : (low, high);
        }

        MeshAgain(touched);
    }

    /// <summary>Blocks in a slab of a chunk, which is a cube: as many rows as a chunk is wide</summary>
    private const int SlabVolume = Chunk.Size * Chunk.SlabHeight * Chunk.Size;

    /// <summary>Where a block sits in its slab's array, from its place in the chunk and its row in the slab</summary>
    private static int SlabOffset(int x, int rowInSlab, int z) => x + Chunk.Size * (z + Chunk.Size * rowInSlab);

    private delegate void SlabInVolume(Chunk chunk, ChunkCoord coord, int slab, ref RowCutter rows);

    /// <summary>
    /// Every loaded slab with something solid in it that the volume reaches into, with its rows
    /// sorted against the volume. A slab is the unit because it is a cube of the world's grid
    /// with an array of its own, or none at all: rows are copied and cleared straight in it.
    /// </summary>
    private void ForEachSlabIn(FrustumVolume volume, SlabInVolume visit)
    {
        if (!TryGetRange(volume, out (int X, int Y, int Z) min, out (int X, int Y, int Z) max)) return;

        Span<float> scratch = stackalloc float[RowCutter.ScratchLength];

        for (int chunkZ = FloorDiv(min.Z, Chunk.Size); chunkZ <= FloorDiv(max.Z, Chunk.Size); chunkZ++)
        for (int chunkX = FloorDiv(min.X, Chunk.Size); chunkX <= FloorDiv(max.X, Chunk.Size); chunkX++)
        {
            var coord = new ChunkCoord(chunkX, chunkZ);
            if (!_chunks.TryGetValue(coord, out Chunk? chunk)) continue;

            for (int slab = min.Y / Chunk.SlabHeight; slab <= max.Y / Chunk.SlabHeight; slab++)
            {
                if (chunk.SlabBlocks(slab, out byte uniform) == null && !BlockRegistry.IsSolid(uniform)) continue;

                var first = new Vector3(chunkX * Chunk.Size + 0.5f, slab * Chunk.SlabHeight + 0.5f, chunkZ * Chunk.Size + 0.5f);
                var rows = new RowCutter(volume, first, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Chunk.Size, VolumeCut.HalfDiagonal, scratch);

                if (!rows.Outside) visit(chunk, coord, slab, ref rows);
            }
        }
    }

    /// <summary>The blocks under the volume's bounding box, cut to the height of the world</summary>
    private bool TryGetRange(FrustumVolume volume, out (int X, int Y, int Z) min, out (int X, int Y, int Z) max)
    {
        BoundingBox bounds = volume.Bounds;

        min = ((int)MathF.Floor(bounds.Min.X), Math.Max(0, (int)MathF.Floor(bounds.Min.Y)), (int)MathF.Floor(bounds.Min.Z));
        max = ((int)MathF.Floor(bounds.Max.X), Math.Min(Height - 1, (int)MathF.Floor(bounds.Max.Y)), (int)MathF.Floor(bounds.Max.Z));

        return min.Y <= max.Y;
    }

    private static byte[] ClipBlock(byte[]? field, FrustumVolume volume, int x, int y, int z, bool keepInside)
    {
        const float cell = SubVoxels.CellSize;
        const float half = cell * 0.5f;

        return VolumeCut.Clip(field, volume, new Vector3(x + half, y + half, z + half),
            new Vector3(cell, 0f, 0f), new Vector3(0f, cell, 0f), new Vector3(0f, 0f, cell), cell, keepInside);
    }
}
