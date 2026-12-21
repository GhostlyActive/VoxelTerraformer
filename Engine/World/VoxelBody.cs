using Raylib_cs;
using System.Numerics;
using VoxelEngine.MathTools;

namespace VoxelEngine.World;

/// <summary>
/// A free-standing voxel body: a planet, a moon, an asteroid, a piece cut out of the terrain.
/// Unlike the streamed <see cref="VoxelWorld"/> it has a fixed side length, no neighbours and a
/// place of its own in space: position, the size of a single voxel, a spin around its Y axis and
/// any orientation on top. Voxels can carry a sub-voxel shape, the same fields the world uses.
///
/// The grid is split into cubes of <see cref="ChunkSize"/> so a hit only forces the few sub-chunks
/// it touched to be remeshed. Without that, a planet of a hundred voxels across would rebuild a
/// million voxels for every shot.
/// </summary>
/// <summary>Reports a voxel a carve took out: its centre in world space and the material that was there</summary>
public delegate void VoxelRemoved(Vector3 worldPosition, byte block);

public sealed class VoxelBody
{
    /// <summary>Side length of one meshing sub-chunk; <see cref="Size"/> has to be a multiple of it</summary>
    public const int ChunkSize = 32;

    private readonly byte[] _blocks;
    private readonly Dictionary<int, byte[]> _refinements = new();
    private readonly bool[] _chunkDirty;
    private readonly int _chunksPerAxis;

    private readonly Vector3 _gridCenter;

    public string Name { get; }

    /// <summary>Grid resolution: the body is Size³ voxels</summary>
    public int Size { get; }

    /// <summary>Side length of one voxel in metres</summary>
    public float VoxelScale { get; }

    /// <summary>Centre of the body in world coordinates</summary>
    public Vector3 Position { get; set; }

    /// <summary>Own rotation around the Y axis, in radians</summary>
    public float Spin { get; set; }

    public float SpinSpeed { get; init; }

    /// <summary>Turn in space on top of <see cref="Spin"/>: identity for a planet, anything at all for a piece of terrain put down at an angle</summary>
    public Quaternion Orientation { get; set; } = Quaternion.Identity;

    /// <summary>Both turns together: the spin around the body's own Y axis first, then the orientation</summary>
    public Quaternion Rotation => Quaternion.Normalize(Orientation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, Spin));

    /// <summary>
    /// Voxel coordinate the colour pattern is laid out from. A piece cut out of the terrain keeps
    /// the world position of its first voxel here, and with it the colours it had in place.
    /// </summary>
    public (int X, int Y, int Z) ColorOrigin { get; init; }

    /// <summary>
    /// Shade the faces like the terrain's ("top is bright, bottom is dark"), laid out by the
    /// world's up rather than the body's, so a piece of terrain looks like the terrain it came
    /// from however it is turned. Planets leave it off: every side of them faces the sun at some
    /// point.
    /// </summary>
    public bool WorldShade { get; init; }

    /// <summary>Radius of the filled sphere in metres, set by <see cref="FillSphere"/></summary>
    public float SurfaceRadius { get; private set; }

    /// <summary>Radius in metres below which only core material sits, set by <see cref="FillSphere"/></summary>
    public float CoreRadius { get; private set; }

    /// <summary>Radius of the bounding sphere, for coarse hit tests and collision</summary>
    public float BoundingRadius => Size * 0.5f * MathF.Sqrt(3f) * VoxelScale;

    public int ChunkCount => _chunkDirty.Length;

    public VoxelBody(string name, int size, float voxelScale, float spinSpeed = 0f)
    {
        if (size <= 0 || size % ChunkSize != 0)
            throw new ArgumentException($"Size has to be a positive multiple of {ChunkSize}", nameof(size));

        Name = name;
        Size = size;
        VoxelScale = voxelScale;
        SpinSpeed = spinSpeed;

        _blocks = new byte[size * size * size];
        _chunksPerAxis = size / ChunkSize;
        _chunkDirty = new bool[_chunksPerAxis * _chunksPerAxis * _chunksPerAxis];
        _gridCenter = new Vector3(size * 0.5f);

        Array.Fill(_chunkDirty, true);
    }

    public void Advance(float dt) => Spin = (Spin + SpinSpeed * dt) % MathF.Tau;

    public bool IsChunkDirty(int chunkIndex) => _chunkDirty[chunkIndex];

    public void MarkChunkClean(int chunkIndex) => _chunkDirty[chunkIndex] = false;

    /// <summary>Voxel coordinate of a sub-chunk's lower corner</summary>
    public (int X, int Y, int Z) ChunkOrigin(int chunkIndex)
    {
        int x = chunkIndex % _chunksPerAxis;
        int z = chunkIndex / _chunksPerAxis % _chunksPerAxis;
        int y = chunkIndex / (_chunksPerAxis * _chunksPerAxis);

        return (x * ChunkSize, y * ChunkSize, z * ChunkSize);
    }

    public int Get(int x, int y, int z)
    {
        if (!InBounds(x, y, z)) return BlockRegistry.Air;
        return _blocks[Index(x, y, z)];
    }

    public void Set(int x, int y, int z, byte id)
    {
        if (!InBounds(x, y, z)) return;

        int index = Index(x, y, z);
        if (_blocks[index] == id) return;

        _blocks[index] = id;
        _refinements.Remove(index); // a new block starts whole, as in the world
        MarkDirtyAround(x, y, z, x, y, z);
    }

    public int RefinementCount => _refinements.Count;

    public bool TryGetRefinement(int x, int y, int z, out byte[] field)
    {
        field = null!;
        return InBounds(x, y, z) && _refinements.TryGetValue(Index(x, y, z), out field!);
    }

    /// <summary>
    /// Give a solid voxel a sub-voxel shape. A full field takes the shape away again, an empty one
    /// the voxel. The field is kept, not copied, and has to stay unchanged from here on.
    /// </summary>
    public void SetRefinement(int x, int y, int z, byte[] field)
    {
        if (!InBounds(x, y, z)) return;

        int index = Index(x, y, z);
        if (!BlockRegistry.IsSolid(_blocks[index])) return;

        if (SubVoxels.IsEmpty(field))
        {
            _blocks[index] = BlockRegistry.Air;
            _refinements.Remove(index);
        }
        else if (SubVoxels.IsFull(field)) _refinements.Remove(index);
        else _refinements[index] = field;

        MarkDirtyAround(x, y, z, x, y, z);
    }

    /// <summary>For the mesher: every shaped voxel, keyed like <see cref="Coordinates"/> expects</summary>
    internal IReadOnlyDictionary<int, byte[]> Refinements => _refinements;

    internal (int X, int Y, int Z) Coordinates(int index)
        => (index % Size, index / (Size * Size), index / Size % Size);

    /// <summary>Remesh everything, for instance because the look changed</summary>
    public void MarkAllDirty() => Array.Fill(_chunkDirty, true);

    /// <summary>A world point in the body's voxel coordinates (0..Size)</summary>
    public Vector3 ToLocal(Vector3 worldPoint)
        => Vector3.Transform(worldPoint - Position, Quaternion.Conjugate(Rotation)) / VoxelScale + _gridCenter;

    /// <summary>A point in voxel coordinates back into the world</summary>
    public Vector3 ToWorld(Vector3 localPoint)
        => Position + Vector3.Transform((localPoint - _gridCenter) * VoxelScale, Rotation);

    /// <summary>A direction from the body's frame into the world</summary>
    public Vector3 DirectionToWorld(Vector3 localDirection) => Vector3.Transform(localDirection, Rotation);

    /// <summary>A world direction into the body's frame, so it turns with the body</summary>
    public Vector3 DirectionToLocal(Vector3 worldDirection) => Vector3.Transform(worldDirection, Quaternion.Conjugate(Rotation));

    /// <summary>Straight up from the body's centre through a world point</summary>
    public Vector3 UpAt(Vector3 worldPoint)
    {
        Vector3 up = worldPoint - Position;
        return up.LengthSquared() < 1e-6f ? Vector3.UnitY : Vector3.Normalize(up);
    }

    /// <summary>Solid at a world point, down to the sub-voxel shape</summary>
    public bool IsSolidAt(Vector3 worldPoint) => IsSolidLocal(ToLocal(worldPoint));

    private bool IsSolidLocal(Vector3 local)
    {
        int x = (int)MathF.Floor(local.X);
        int y = (int)MathF.Floor(local.Y);
        int z = (int)MathF.Floor(local.Z);
        if (!InBounds(x, y, z)) return false;

        int index = Index(x, y, z);
        if (!BlockRegistry.IsSolid(_blocks[index])) return false;
        if (!_refinements.TryGetValue(index, out byte[]? field)) return true;

        int sx = Math.Min((int)((local.X - x) * SubVoxels.Divisions), SubVoxels.LowMask);
        int sy = Math.Min((int)((local.Y - y) * SubVoxels.Divisions), SubVoxels.LowMask);
        int sz = Math.Min((int)((local.Z - z) * SubVoxels.Divisions), SubVoxels.LowMask);
        return SubVoxels.IsSolid(field, sx, sy, sz);
    }

    /// <summary>
    /// Does anything solid of the body reach into a world-space box? Exact down to the sub-voxel
    /// cells: in the body's frame the box is a turned box, and each solid cell near it is tested
    /// against it on the separating axes. Merely touching does not count, so a player standing on
    /// a surface is not inside it.
    /// </summary>
    public bool OverlapsBox(BoundingBox box)
    {
        Vector3 worldCenter = (box.Min + box.Max) * 0.5f;
        float reach = BoundingRadius + Vector3.Distance(box.Min, box.Max) * 0.5f;
        if (Vector3.DistanceSquared(worldCenter, Position) > reach * reach) return false;

        // The box in voxel coordinates: its centre and its three half-axes
        Vector3 half = (box.Max - box.Min) * (0.5f / VoxelScale);
        Vector3 center = ToLocal(worldCenter);
        Vector3 axisX = DirectionToLocal(Vector3.UnitX) * half.X;
        Vector3 axisY = DirectionToLocal(Vector3.UnitY) * half.Y;
        Vector3 axisZ = DirectionToLocal(Vector3.UnitZ) * half.Z;

        Vector3 extent = Vector3.Abs(axisX) + Vector3.Abs(axisY) + Vector3.Abs(axisZ);
        Vector3 min = center - extent;
        Vector3 max = center + extent;

        int x0 = Math.Max(0, (int)MathF.Floor(min.X)), x1 = Math.Min(Size - 1, (int)MathF.Floor(max.X));
        int y0 = Math.Max(0, (int)MathF.Floor(min.Y)), y1 = Math.Min(Size - 1, (int)MathF.Floor(max.Y));
        int z0 = Math.Max(0, (int)MathF.Floor(min.Z)), z1 = Math.Min(Size - 1, (int)MathF.Floor(max.Z));

        for (int y = y0; y <= y1; y++)
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
        {
            int index = Index(x, y, z);
            if (!BlockRegistry.IsSolid(_blocks[index])) continue;

            var corner = new Vector3(x, y, z);
            if (!BoxMeetsCube(center, axisX, axisY, axisZ, corner + new Vector3(0.5f), 0.5f)) continue;
            if (!_refinements.TryGetValue(index, out byte[]? field)) return true;

            // Only the cells of the voxel the box's bounds reach into
            const float cell = SubVoxels.CellSize;
            int sx0 = Math.Max(0, (int)MathF.Floor((min.X - x) * SubVoxels.Divisions));
            int sx1 = Math.Min(SubVoxels.LowMask, (int)MathF.Floor((max.X - x) * SubVoxels.Divisions));
            int sy0 = Math.Max(0, (int)MathF.Floor((min.Y - y) * SubVoxels.Divisions));
            int sy1 = Math.Min(SubVoxels.LowMask, (int)MathF.Floor((max.Y - y) * SubVoxels.Divisions));
            int sz0 = Math.Max(0, (int)MathF.Floor((min.Z - z) * SubVoxels.Divisions));
            int sz1 = Math.Min(SubVoxels.LowMask, (int)MathF.Floor((max.Z - z) * SubVoxels.Divisions));

            for (int sy = sy0; sy <= sy1; sy++)
            for (int sz = sz0; sz <= sz1; sz++)
            for (int sx = sx0; sx <= sx1; sx++)
            {
                if (!SubVoxels.IsSolid(field, sx, sy, sz)) continue;

                var cellCenter = corner + new Vector3((sx + 0.5f) * cell, (sy + 0.5f) * cell, (sz + 0.5f) * cell);
                if (BoxMeetsCube(center, axisX, axisY, axisZ, cellCenter, cell * 0.5f)) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Separating-axis test of a turned box (centre and three half-axes) against an axis-aligned
    /// cube: they overlap unless one of the fifteen axes (the cube's three, the box's three and
    /// the nine crossings of both) keeps them apart. Touching counts as apart.
    /// </summary>
    private static bool BoxMeetsCube(Vector3 boxCenter, Vector3 u0, Vector3 u1, Vector3 u2, Vector3 cubeCenter, float cubeHalf)
    {
        Vector3 offset = boxCenter - cubeCenter;

        for (int k = 0; k < 3; k++)
            if (MathF.Abs(offset[k]) >= cubeHalf + MathF.Abs(u0[k]) + MathF.Abs(u1[k]) + MathF.Abs(u2[k])) return false;

        // The box's own axes, left unnormalised: both sides of the test scale alike
        if (Apart(offset, u0, u0, u1, u2, cubeHalf)) return false;
        if (Apart(offset, u1, u0, u1, u2, cubeHalf)) return false;
        if (Apart(offset, u2, u0, u1, u2, cubeHalf)) return false;

        foreach (Vector3 u in stackalloc[] { u0, u1, u2 })
        {
            if (Apart(offset, new Vector3(0f, -u.Z, u.Y), u0, u1, u2, cubeHalf)) return false; // x cross u
            if (Apart(offset, new Vector3(u.Z, 0f, -u.X), u0, u1, u2, cubeHalf)) return false; // y cross u
            if (Apart(offset, new Vector3(-u.Y, u.X, 0f), u0, u1, u2, cubeHalf)) return false; // z cross u
        }

        return true;
    }

    private static bool Apart(Vector3 offset, Vector3 axis, Vector3 u0, Vector3 u1, Vector3 u2, float cubeHalf)
    {
        // A crossing of two parallel edges has no direction and separates nothing
        if (axis.LengthSquared() < 1e-12f) return false;

        float cube = cubeHalf * (MathF.Abs(axis.X) + MathF.Abs(axis.Y) + MathF.Abs(axis.Z));
        float box = MathF.Abs(Vector3.Dot(u0, axis)) + MathF.Abs(Vector3.Dot(u1, axis)) + MathF.Abs(Vector3.Dot(u2, axis));
        return MathF.Abs(Vector3.Dot(offset, axis)) >= cube + box;
    }

    /// <summary>The box in voxel coordinates, clamped to the grid, that holds all the given world points</summary>
    private (Vector3 Min, Vector3 Max) LocalBounds(ReadOnlySpan<Vector3> worldPoints)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (Vector3 point in worldPoints)
        {
            Vector3 local = ToLocal(point);
            min = Vector3.Min(min, local);
            max = Vector3.Max(max, local);
        }

        var limit = new Vector3(Size - 0.001f);
        return (Vector3.Clamp(min, Vector3.Zero, limit), Vector3.Clamp(max, Vector3.Zero, limit));
    }

    /// <summary>
    /// A copy of the part of the body inside <paramref name="volume"/>, on the same lattice and in
    /// the same place, so nothing is resampled, in a grid cut down to what it holds. Voxels the
    /// volume's faces cut through keep only their inside part, at sub-voxel precision, within
    /// <paramref name="preciseReach"/> metres of the eye; further out each goes whole to the side
    /// its centre is on. Null when nothing solid lies inside.
    /// </summary>
    public VoxelBody? CopyInside(FrustumVolume volume, float preciseReach = float.PositiveInfinity)
    {
        var kept = new List<Voxel>();

        ForEachSolidIn(volume, preciseReach, (x, y, z, index, fullyInside) =>
        {
            _refinements.TryGetValue(index, out byte[]? field);

            if (!fullyInside)
            {
                field = ClipVoxel(field, volume, x, y, z, keepInside: true);
                if (SubVoxels.IsEmpty(field)) return;
                if (SubVoxels.IsFull(field)) field = null;
            }

            kept.Add(new Voxel(x, y, z, _blocks[index], field));
        });

        return kept.Count == 0 ? null : Cropped(Name, kept, this);
    }

    /// <summary>A voxel on its way into a new body: coordinates in the grid it came from, material and sub-voxel shape</summary>
    internal readonly record struct Voxel(int X, int Y, int Z, byte Id, byte[]? Field);

    /// <summary>
    /// A body of just <paramref name="voxels"/>, in the smallest grid that holds them. They keep
    /// their lattice, their place and their colours: <paramref name="source"/> is the body they
    /// came from, or null for the world, whose lattice is its axes at one metre.
    /// </summary>
    internal static VoxelBody Cropped(string name, IReadOnlyList<Voxel> voxels, VoxelBody? source)
    {
        var min = (X: int.MaxValue, Y: int.MaxValue, Z: int.MaxValue);
        var max = (X: int.MinValue, Y: int.MinValue, Z: int.MinValue);
        foreach (Voxel voxel in voxels)
        {
            min = (Math.Min(min.X, voxel.X), Math.Min(min.Y, voxel.Y), Math.Min(min.Z, voxel.Z));
            max = (Math.Max(max.X, voxel.X), Math.Max(max.Y, voxel.Y), Math.Max(max.Z, voxel.Z));
        }

        int extent = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)) + 1;
        int size = (extent + ChunkSize - 1) / ChunkSize * ChunkSize;

        // The new grid's centre, in the coordinates the voxels came with
        Vector3 centre = new Vector3(min.X, min.Y, min.Z) + new Vector3(size * 0.5f);

        VoxelBody body = source == null
            ? new VoxelBody(name, size, 1f)
            {
                Position = centre,
                ColorOrigin = min,
                WorldShade = true,
            }
            : new VoxelBody(name, size, source.VoxelScale, source.SpinSpeed)
            {
                Position = source.ToWorld(centre),
                Spin = source.Spin,
                Orientation = source.Orientation,
                ColorOrigin = (source.ColorOrigin.X + min.X, source.ColorOrigin.Y + min.Y, source.ColorOrigin.Z + min.Z),
                WorldShade = source.WorldShade,
            };

        foreach (Voxel voxel in voxels)
        {
            int index = body.Index(voxel.X - min.X, voxel.Y - min.Y, voxel.Z - min.Z);
            body._blocks[index] = voxel.Id;
            if (voxel.Field != null) body._refinements[index] = voxel.Field;
        }

        return body;
    }

    /// <summary>
    /// Removes what lies inside <paramref name="volume"/>, cutting the voxels on its faces at
    /// sub-voxel precision within <paramref name="preciseReach"/> metres of the eye and whole
    /// beyond, the same way <see cref="CopyInside"/> takes them. Returns how many voxels changed;
    /// only their sub-chunks are remeshed.
    /// </summary>
    public int CarveInside(FrustumVolume volume, float preciseReach = float.PositiveInfinity)
    {
        int changed = 0;
        var low = (X: int.MaxValue, Y: int.MaxValue, Z: int.MaxValue);
        var high = (X: int.MinValue, Y: int.MinValue, Z: int.MinValue);

        ForEachSolidIn(volume, preciseReach, (x, y, z, index, fullyInside) =>
        {
            changed++;
            low = (Math.Min(low.X, x), Math.Min(low.Y, y), Math.Min(low.Z, z));
            high = (Math.Max(high.X, x), Math.Max(high.Y, y), Math.Max(high.Z, z));

            if (!fullyInside)
            {
                _refinements.TryGetValue(index, out byte[]? existing);
                byte[] field = ClipVoxel(existing, volume, x, y, z, keepInside: false);

                if (SubVoxels.IsFull(field))
                {
                    _refinements.Remove(index);
                    return;
                }

                if (!SubVoxels.IsEmpty(field))
                {
                    _refinements[index] = field;
                    return;
                }
            }

            _blocks[index] = BlockRegistry.Air;
            _refinements.Remove(index);
        });

        if (changed > 0) MarkDirtyAround(low.X, low.Y, low.Z, high.X, high.Y, high.Z);
        return changed;
    }

    private delegate void SolidVoxel(int x, int y, int z, int index, bool fullyInside);

    /// <summary>
    /// Every solid voxel that reaches into the volume, and whether it lies inside entirely. A voxel
    /// on a face further than <paramref name="preciseReach"/> from the eye counts as entirely
    /// inside or not there at all, by <see cref="VolumeCut.WholeBeyondReach"/>.
    /// </summary>
    private void ForEachSolidIn(FrustumVolume volume, float preciseReach, SolidVoxel visit)
    {
        // A body the volume does not come near is not worth walking through
        if (volume.SignedDistance(Position) < -BoundingRadius) return;
        Vector3 nearest = Vector3.Clamp(Position, volume.Bounds.Min, volume.Bounds.Max);
        if (Vector3.DistanceSquared(nearest, Position) > BoundingRadius * BoundingRadius) return;

        (Vector3 min, Vector3 max) = LocalBounds(volume.Corners);
        float margin = VolumeCut.HalfDiagonal * VoxelScale;

        for (int y = (int)MathF.Floor(min.Y); y <= (int)MathF.Floor(max.Y); y++)
        for (int z = (int)MathF.Floor(min.Z); z <= (int)MathF.Floor(max.Z); z++)
        for (int x = (int)MathF.Floor(min.X); x <= (int)MathF.Floor(max.X); x++)
        {
            int index = Index(x, y, z);
            if (!BlockRegistry.IsSolid(_blocks[index])) continue;

            Vector3 center = ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
            float distance = volume.SignedDistance(center);
            if (distance < -margin) continue;

            bool fullyInside = distance > margin;
            if (!fullyInside && VolumeCut.WholeBeyondReach(volume, center, distance, preciseReach, out bool inside))
            {
                if (!inside) continue;
                fullyInside = true;
            }

            visit(x, y, z, index, fullyInside);
        }
    }

    private byte[] ClipVoxel(byte[]? field, FrustumVolume volume, int x, int y, int z, bool keepInside)
    {
        const float cell = SubVoxels.CellSize;

        Vector3 firstCell = ToWorld(new Vector3(x + cell * 0.5f, y + cell * 0.5f, z + cell * 0.5f));
        Vector3 stepX = DirectionToWorld(Vector3.UnitX) * (cell * VoxelScale);
        Vector3 stepY = DirectionToWorld(Vector3.UnitY) * (cell * VoxelScale);
        Vector3 stepZ = DirectionToWorld(Vector3.UnitZ) * (cell * VoxelScale);

        return VolumeCut.Clip(field, volume, firstCell, stepX, stepY, stepZ, cell * VoxelScale, keepInside);
    }

    /// <summary>
    /// Blast a sphere out of the body. Returns how many voxels were removed; 0 means the hit
    /// landed beside it and the caller can discard it.
    /// </summary>
    public int Carve(Vector3 worldCenter, float worldRadius)
        => Carve(worldCenter, worldRadius, BlockRegistry.Air, out _);

    /// <summary>
    /// Same, but also counts how many voxels of <paramref name="watchMaterial"/> went with it —
    /// which is how a game notices that a shot has reached something that should not be touched.
    ///
    /// <paramref name="report"/> hands back every <paramref name="reportEvery"/>-th removed voxel,
    /// so a caller can turn the material it just destroyed into flying rubble instead of inventing
    /// debris out of nothing. Sampling matters: a planet-sized carve removes hundreds of thousands
    /// of voxels and nobody wants a chunk for each.
    /// </summary>
    public int Carve(Vector3 worldCenter, float worldRadius, byte watchMaterial, out int watchedRemoved,
        VoxelRemoved? report = null, int reportEvery = 1)
    {
        Vector3 center = ToLocal(worldCenter);
        float radius = worldRadius / VoxelScale;

        int minX = Math.Max(0, (int)MathF.Floor(center.X - radius));
        int maxX = Math.Min(Size - 1, (int)MathF.Ceiling(center.X + radius));
        int minY = Math.Max(0, (int)MathF.Floor(center.Y - radius));
        int maxY = Math.Min(Size - 1, (int)MathF.Ceiling(center.Y + radius));
        int minZ = Math.Max(0, (int)MathF.Floor(center.Z - radius));
        int maxZ = Math.Min(Size - 1, (int)MathF.Ceiling(center.Z + radius));

        int removed = 0;
        watchedRemoved = 0;

        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            int index = Index(x, y, z);
            byte block = _blocks[index];
            if (!BlockRegistry.IsSolid(block)) continue;

            var voxelCenter = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            if (Vector3.DistanceSquared(voxelCenter, center) > radius * radius) continue;

            _blocks[index] = BlockRegistry.Air;
            _refinements.Remove(index);
            removed++;
            if (block == watchMaterial) watchedRemoved++;

            if (report != null && removed % reportEvery == 0) report(ToWorld(voxelCenter), block);
        }

        if (removed > 0) MarkDirtyAround(minX, minY, minZ, maxX, maxY, maxZ);
        return removed;
    }

    public int CountSolid()
    {
        int solid = 0;
        foreach (byte block in _blocks)
            if (BlockRegistry.IsSolid(block)) solid++;

        return solid;
    }

    /// <summary>
    /// Fill the body as a sphere. <paramref name="roughness"/> ruffles the surface with 3D noise,
    /// <paramref name="crustDepth"/> is the thickness of the crust in voxels; below it the core
    /// material shows through as soon as something is taken off.
    /// </summary>
    public void FillSphere(float radiusVoxels, byte crust, byte core, int seed, float roughness = 0.12f, int crustDepth = 4)
    {
        SurfaceRadius = radiusVoxels * VoxelScale;
        CoreRadius = MathF.Max(0f, (radiusVoxels - crustDepth) * VoxelScale);

        // The noise frequency is tied to the grid, so a large body gets more surface detail rather
        // than the same handful of bumps stretched over it. Kept low enough that the result reads
        // as continents and basins instead of fine corrugation.
        float frequency = 3.2f / Size;
        float fineFrequency = frequency * 4.5f;

        // The bumps stay within this share of the radius (coarse and fine noise are both -0.5..0.5),
        // so anything deeper than that plus the crust is core and anything further out is air,
        // without asking the noise. On a planet of 250 voxels that is most of the volume.
        float bumpLimit = roughness * 2f * 0.57f;
        float deepestSurface = radiusVoxels * (1f - bumpLimit);
        float highestSurface = radiusVoxels * (1f + bumpLimit);

        Parallel.For(0, Size, y =>
        {
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                var voxel = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
                float distance = Vector3.Distance(voxel, _gridCenter);

                if (distance > highestSurface) continue;

                if (distance <= deepestSurface - crustDepth)
                {
                    _blocks[Index(x, y, z)] = core;
                    continue;
                }

                // Two scales of noise: the coarse one shapes basins and ridges, the fine one breaks up
                // the concentric terraces a voxelised sphere would otherwise show as tree rings
                float coarse = Noise.Fbm3D(x * frequency, y * frequency, z * frequency, seed, 4, 0.5f, 2f) - 0.5f;
                float fine = Noise.Fbm3D(x * fineFrequency, y * fineFrequency, z * fineFrequency, seed + 777, 2, 0.5f, 2f) - 0.5f;

                float bumps = coarse * 0.78f + fine * 0.36f;
                float surface = radiusVoxels * (1f + bumps * roughness * 2f);

                if (distance > surface) continue;

                _blocks[Index(x, y, z)] = distance > surface - crustDepth ? crust : core;
            }
        });

        Array.Fill(_chunkDirty, true);
    }

    // A voxel on a chunk border also changes the faces of the neighbouring chunk, so the range is
    // widened by one before it is converted to chunk indices
    private void MarkDirtyAround(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
    {
        int cx0 = Math.Max(0, (minX - 1) / ChunkSize);
        int cy0 = Math.Max(0, (minY - 1) / ChunkSize);
        int cz0 = Math.Max(0, (minZ - 1) / ChunkSize);
        int cx1 = Math.Min(_chunksPerAxis - 1, (maxX + 1) / ChunkSize);
        int cy1 = Math.Min(_chunksPerAxis - 1, (maxY + 1) / ChunkSize);
        int cz1 = Math.Min(_chunksPerAxis - 1, (maxZ + 1) / ChunkSize);

        for (int cy = cy0; cy <= cy1; cy++)
        for (int cz = cz0; cz <= cz1; cz++)
        for (int cx = cx0; cx <= cx1; cx++)
            _chunkDirty[cx + _chunksPerAxis * (cz + _chunksPerAxis * cy)] = true;
    }

    private bool InBounds(int x, int y, int z)
        => x >= 0 && x < Size && y >= 0 && y < Size && z >= 0 && z < Size;

    private int Index(int x, int y, int z) => x + Size * (z + Size * y);
}
