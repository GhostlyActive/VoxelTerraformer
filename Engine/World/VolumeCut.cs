using System.Numerics;
using VoxelEngine.MathTools;

namespace VoxelEngine.World;

/// <summary>
/// Cuts single voxels along the faces of a <see cref="FrustumVolume"/>, for the world and for voxel
/// bodies alike. The cut runs through the sub-voxel field with a fill that falls off linearly
/// across the face, so it lies on the face itself rather than on the stair of whole cells.
/// Keeping the inside of a voxel and keeping its outside split its fill between the two exactly,
/// which is why a photograph put back where it was taken closes without a seam.
/// </summary>
internal static class VolumeCut
{
    /// <summary>Half the diagonal of a unit cube: a voxel whose centre lies further than this from every face is entirely on one side</summary>
    public const float HalfDiagonal = 0.8660254f;

    /// <summary>
    /// Is a voxel on a face too far from the eye to be cut? Out there it covers a few pixels,
    /// while its cut would add a hundred-odd triangles for the stair of cells across it; so it
    /// goes whole to the side its centre is on, <paramref name="inside"/> or not. Copy and carve
    /// decide alike, which keeps their split exact.
    /// </summary>
    public static bool WholeBeyondReach(FrustumVolume volume, Vector3 center, float distance, float preciseReach, out bool inside)
    {
        inside = distance > 0f;
        return Vector3.DistanceSquared(center, volume.Pose.Position) > preciseReach * preciseReach;
    }

    /// <summary>
    /// The field of one voxel with only its part inside (<paramref name="keepInside"/>) or outside
    /// the volume left. A null <paramref name="source"/> stands for a full voxel. Cell (i, j, k)
    /// has its centre at <paramref name="firstCell"/> + i * stepX + j * stepY + k * stepZ in world
    /// space. Always a new array; whether it came out empty, full or in between is the caller's
    /// question.
    /// </summary>
    public static byte[] Clip(byte[]? source, FrustumVolume volume, Vector3 firstCell,
        Vector3 stepX, Vector3 stepY, Vector3 stepZ, float cellSize, bool keepInside)
    {
        var field = new byte[SubVoxels.CellCount];

        // Only the faces that pass through the voxel matter: half a cell inside a face the
        // coverage is 1 whatever that face does. Usually one or two are left, and along the grid
        // their distances change by a constant step, so a cell costs a few additions.
        Vector3 center = firstCell + (stepX + stepY + stepZ) * ((SubVoxels.Divisions - 1) * 0.5f);
        float reach = HalfDiagonal * cellSize * SubVoxels.Divisions + cellSize * 0.5f;

        Span<float> start = stackalloc float[6];
        Span<float> alongX = stackalloc float[6];
        Span<float> alongY = stackalloc float[6];
        Span<float> alongZ = stackalloc float[6];
        int count = 0;

        foreach (Vector4 face in volume.Faces)
        {
            var normal = new Vector3(face.X, face.Y, face.Z);
            float distance = Vector3.Dot(normal, center) + face.W;
            if (distance > reach) continue;

            if (distance < -reach)
            {
                // Entirely outside: nothing of it is inside, all of it stays outside
                if (keepInside) return field;
                return source != null ? (byte[])source.Clone() : SubVoxels.NewFull();
            }

            start[count] = Vector3.Dot(normal, firstCell) + face.W;
            alongX[count] = Vector3.Dot(normal, stepX);
            alongY[count] = Vector3.Dot(normal, stepY);
            alongZ[count] = Vector3.Dot(normal, stepZ);
            count++;
        }

        for (int sz = 0; sz < SubVoxels.Divisions; sz++)
        for (int sy = 0; sy < SubVoxels.Divisions; sy++)
        for (int sx = 0; sx < SubVoxels.Divisions; sx++)
        {
            int cell = SubVoxels.CellIndex(sx, sy, sz);
            float fill = source?[cell] ?? 255f;
            if (fill == 0f) continue;

            float distance = float.MaxValue;
            for (int f = 0; f < count; f++)
                distance = MathF.Min(distance, start[f] + alongX[f] * sx + alongY[f] * sy + alongZ[f] * sz);

            // The same share FrustumVolume.Coverage gives, from the faces that decide it here
            float inside = count == 0 ? 1f : Math.Clamp(0.5f + distance / cellSize, 0f, 1f);
            field[cell] = SubVoxels.Quantize(fill * (keepInside ? inside : 1f - inside));
        }

        return field;
    }
}
