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
    /// body's grid is the world's grid moved and cut down to what it holds, so nothing is
    /// resampled, and it keeps the colours it had here. Blocks the volume's faces cut through keep
    /// only their inside part, at sub-voxel precision, within <paramref name="preciseReach"/>
    /// metres of the eye; further out each goes whole to the side its centre is on. Null when
    /// nothing solid was inside, or nothing there was loaded.
    /// </summary>
    public VoxelBody? CopyInside(FrustumVolume volume, string name, float preciseReach = float.PositiveInfinity)
    {
        if (!TryGetRange(volume, out (int X, int Y, int Z) min, out (int X, int Y, int Z) max)) return null;

        var kept = new List<VoxelBody.Voxel>();

        ForEachSolidIn(volume, min, max, preciseReach, (x, y, z, _, id, field, fullyInside) =>
        {
            if (!fullyInside)
            {
                field = ClipBlock(field, volume, x, y, z, keepInside: true);
                if (SubVoxels.IsEmpty(field)) return;
                if (SubVoxels.IsFull(field)) field = null;
            }

            kept.Add(new VoxelBody.Voxel(x, y, z, (byte)id, field));
        });

        return kept.Count == 0 ? null : VoxelBody.Cropped(name, kept, source: null);
    }

    /// <summary>
    /// Removes everything inside <paramref name="volume"/>, cutting the blocks on its faces at
    /// sub-voxel precision within <paramref name="preciseReach"/> metres of the eye and whole
    /// beyond, the same way <see cref="CopyInside"/> takes them. Returns whether anything changed.
    /// </summary>
    public bool CarveInside(FrustumVolume volume, float preciseReach = float.PositiveInfinity)
    {
        if (!TryGetRange(volume, out (int X, int Y, int Z) min, out (int X, int Y, int Z) max)) return false;

        var touched = new Dictionary<ChunkCoord, (int Low, int High)>();

        ForEachSolidIn(volume, min, max, preciseReach, (x, y, z, chunk, _, field, fullyInside) =>
        {
            var (coord, lx, lz) = WorldToChunk(x, z);

            byte[]? rest = fullyInside ? null : ClipBlock(field, volume, x, y, z, keepInside: false);
            if (rest == null || SubVoxels.IsEmpty(rest)) chunk.SetLocal(lx, y, lz, BlockRegistry.Air, Height);
            else chunk.SetRefinement(lx, y, lz, rest, Height); // a full field removes the entry itself

            touched[coord] = touched.TryGetValue(coord, out var range)
                ? (Math.Min(range.Low, y), Math.Max(range.High, y))
                : (y, y);
        });

        // One event per column instead of one per block. The neighbours come along because face
        // culling and ambient occlusion read one block across the border.
        foreach ((ChunkCoord coord, (int low, int high)) in touched)
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                ChunkDirty?.Invoke(new ChunkCoord(coord.X + dx, coord.Z + dz), low, high, MeshReason.Edit);

        return touched.Count > 0;
    }

    private delegate void SolidBlock(int x, int y, int z, Chunk chunk, int id, byte[]? field, bool fullyInside);

    /// <summary>
    /// Every loaded solid block that reaches into the volume, and whether it lies inside entirely.
    /// A block on a face further than <paramref name="preciseReach"/> from the eye counts as
    /// entirely inside or not there at all, by <see cref="VolumeCut.WholeBeyondReach"/>.
    /// </summary>
    private void ForEachSolidIn(FrustumVolume volume, (int X, int Y, int Z) min, (int X, int Y, int Z) max, float preciseReach, SolidBlock visit)
    {
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Z; z <= max.Z; z++)
        {
            var (coord, lx, lz) = WorldToChunk(x, z);
            if (!_chunks.TryGetValue(coord, out Chunk? chunk)) continue;

            for (int y = min.Y; y <= max.Y; y++)
            {
                int id = chunk.GetLocal(lx, y, lz, Height);
                if (!BlockRegistry.IsSolid(id)) continue;

                var center = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
                float distance = volume.SignedDistance(center);
                if (distance < -VolumeCut.HalfDiagonal) continue;

                bool fullyInside = distance > VolumeCut.HalfDiagonal;
                if (!fullyInside && VolumeCut.WholeBeyondReach(volume, center, distance, preciseReach, out bool inside))
                {
                    if (!inside) continue;
                    fullyInside = true;
                }

                byte[]? field = chunk.TryGetRefinement(lx, y, lz, Height, out byte[] stored) ? stored : null;
                visit(x, y, z, chunk, id, field, fullyInside);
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
