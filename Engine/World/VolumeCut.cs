using System.Numerics;
using VoxelEngine.MathTools;

namespace VoxelEngine.World;

/// <summary>A run of voxels along x in a box, all of them entirely inside a volume: (x .. x + count - 1, y, z)</summary>
internal delegate void RunInside(int x, int y, int z, int count);

/// <summary>A voxel of a box that a face of a volume passes through, or passes close by</summary>
internal delegate void VoxelOnFace(int x, int y, int z);

/// <summary>
/// Sorts the voxels of a box, a sub-chunk of a body or a slab of a chunk, by how they lie against
/// a volume, one row along x at a time. Of the volume's faces only those that pass through the
/// box matter, and along a row a face's distance changes by a constant step: so a row is settled
/// by a division or two, where asking the distance of every voxel adds up to millions of them
/// for a deep photograph.
/// </summary>
internal ref struct RowCutter
{
    /// <summary>Floats of scratch space a cutter needs: four for each of a volume's six faces</summary>
    public const int ScratchLength = 24;

    // Per face that matters: the distance of voxel (0, 0, 0)'s centre inside it, and how that
    // changes with a step along x, y and z
    private readonly Span<float> _faces;
    private readonly int _count;
    private readonly int _size;
    private readonly float _margin;

    /// <summary>No voxel of the box comes near the volume</summary>
    public bool Outside { get; }

    /// <summary>Every voxel of the box lies inside the volume entirely: no face comes near any of them</summary>
    public bool Inside => !Outside && _count == 0;

    /// <summary>
    /// A box of <paramref name="size"/> voxels a side whose voxel (0, 0, 0) has its centre at
    /// <paramref name="first"/>, with the steps to the next voxel along each axis. A voxel whose
    /// centre lies more than <paramref name="margin"/> from every face is entirely on one side.
    /// </summary>
    public RowCutter(FrustumVolume volume, Vector3 first, Vector3 stepX, Vector3 stepY, Vector3 stepZ,
        int size, float margin, Span<float> scratch)
    {
        _faces = scratch;
        _count = 0;
        _size = size;
        _margin = margin;
        Outside = false;

        float span = size - 1;

        foreach (Vector4 face in volume.Faces)
        {
            var normal = new Vector3(face.X, face.Y, face.Z);
            float start = Vector3.Dot(normal, first) + face.W;
            float alongX = Vector3.Dot(normal, stepX);
            float alongY = Vector3.Dot(normal, stepY);
            float alongZ = Vector3.Dot(normal, stepZ);

            float lowest = start + span * (MathF.Min(alongX, 0f) + MathF.Min(alongY, 0f) + MathF.Min(alongZ, 0f));
            float highest = start + span * (MathF.Max(alongX, 0f) + MathF.Max(alongY, 0f) + MathF.Max(alongZ, 0f));

            if (highest < -margin)
            {
                Outside = true;
                return;
            }

            // Well inside this face from corner to corner: it decides nothing here
            if (lowest > margin) continue;

            int at = _count * 4;
            scratch[at] = start;
            scratch[at + 1] = alongX;
            scratch[at + 2] = alongY;
            scratch[at + 3] = alongZ;
            _count++;
        }
    }

    /// <summary>
    /// The row (0 .. size - 1, y, z): the voxels from <paramref name="reachStart"/> up to
    /// <paramref name="reachEnd"/> come near the volume at all, and of those the ones from
    /// <paramref name="insideStart"/> up to <paramref name="insideEnd"/> lie inside it entirely.
    /// The ends are exclusive, and either stretch can be empty.
    /// </summary>
    public void Cut(int y, int z, out int reachStart, out int reachEnd, out int insideStart, out int insideEnd)
    {
        float last = _size - 1;
        float reachLow = 0f, reachHigh = last;
        float insideLow = 0f, insideHigh = last;

        for (int face = 0; face < _count; face++)
        {
            int at = face * 4;
            float start = _faces[at] + _faces[at + 2] * y + _faces[at + 3] * z;
            float along = _faces[at + 1];

            if (MathF.Abs(along) < 1e-6f)
            {
                // The row runs along the face: all of it is on the same side
                if (start < -_margin) reachHigh = -1f;
                if (start <= _margin) insideHigh = -1f;
                continue;
            }

            float reach = (-_margin - start) / along;
            float inside = (_margin - start) / along;

            if (along > 0f)
            {
                reachLow = MathF.Max(reachLow, MathF.Ceiling(reach));
                insideLow = MathF.Max(insideLow, MathF.Floor(inside) + 1f);
            }
            else
            {
                reachHigh = MathF.Min(reachHigh, MathF.Floor(reach));
                insideHigh = MathF.Min(insideHigh, MathF.Ceiling(inside) - 1f);
            }
        }

        // Clamped before the cast: a face nearly along the row puts its crossing far outside an int
        reachStart = (int)MathF.Min(reachLow, _size);
        reachEnd = (int)MathF.Max(reachHigh, -1f) + 1;
        insideStart = (int)MathF.Min(insideLow, _size);
        insideEnd = (int)MathF.Max(insideHigh, -1f) + 1;
    }

    /// <summary>
    /// Every row of the box in turn: the voxels inside entirely as one run, the ones on a face
    /// one by one. Copying and carving walk a box through here, so they sort every voxel alike
    /// and a piece put back where it was taken closes exactly.
    /// </summary>
    public void Walk(RunInside inside, VoxelOnFace onFace)
    {
        for (int y = 0; y < _size; y++)
        for (int z = 0; z < _size; z++)
        {
            Cut(y, z, out int reachStart, out int reachEnd, out int insideStart, out int insideEnd);
            if (reachEnd <= reachStart) continue;

            if (insideEnd <= insideStart)
            {
                for (int x = reachStart; x < reachEnd; x++) onFace(x, y, z);
                continue;
            }

            for (int x = reachStart; x < insideStart; x++) onFace(x, y, z);
            inside(insideStart, y, z, insideEnd - insideStart);
            for (int x = insideEnd; x < reachEnd; x++) onFace(x, y, z);
        }
    }
}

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
    public static bool WholeBeyondReach(FrustumVolume volume, Vector3 center, float preciseReach, out bool inside)
    {
        inside = false;
        if (Vector3.DistanceSquared(center, volume.Pose.Position) <= preciseReach * preciseReach) return false;

        inside = volume.SignedDistance(center) > 0f;
        return true;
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
