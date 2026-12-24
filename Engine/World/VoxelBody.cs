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
/// million voxels for every shot. A sub-chunk of nothing but one block holds no array at all,
/// the way a slab of the world's chunks does: the air around a piece of terrain and the solid
/// rock inside it, like the core of a planet, cost no memory and are skipped as a whole.
/// </summary>
/// <summary>Reports a voxel a carve took out: its centre in world space and the material that was there</summary>
public delegate void VoxelRemoved(Vector3 worldPosition, byte block);

public sealed partial class VoxelBody
{
    private const int ChunkShift = 5;

    /// <summary>Side length of one meshing sub-chunk; <see cref="Size"/> has to be a multiple of it</summary>
    public const int ChunkSize = 1 << ChunkShift;

    private const int ChunkMask = ChunkSize - 1;
    private const int ChunkVolume = ChunkSize * ChunkSize * ChunkSize;

    /// <summary>
    /// The largest grid a body can have. Shaped voxels are kept by their index in the whole grid,
    /// and past this size the index of the last voxel no longer fits an int.
    /// </summary>
    public const int MaxSize = 1280;

    // One entry per sub-chunk: its blocks, or null while the sub-chunk is all one block (_uniform
    // says which). A sub-chunk's own layout is x + ChunkSize * (z + ChunkSize * y), that of a slab
    // in the world, so whole rows go from one to the other in one copy.
    private readonly byte[]?[] _parts;
    private readonly byte[] _uniform;
    private int _allocatedParts;

    // The sub-chunks that hold something or ever did, as a box counted in sub-chunks. A piece
    // of terrain fills a few of the thousands its grid has, and whoever asks what a volume
    // reaches of it need not go through the rest. It only ever grows: a body that was cut
    // down keeps the box of what it was, which is never too small.
    private (int X, int Y, int Z) _heldLow = (int.MaxValue, int.MaxValue, int.MaxValue);
    private (int X, int Y, int Z) _heldHigh = (int.MinValue, int.MinValue, int.MinValue);

    // Shaped voxels: the fields by the voxel's index in the whole grid, and how many each
    // sub-chunk holds, so one without any is told at a glance
    private readonly Dictionary<int, byte[]> _refinements = new();
    private readonly int[] _shaped;
    private readonly bool[] _chunkDirty;
    private readonly int _chunksPerAxis;
    private int _dirtyChunks;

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
        if (size > MaxSize)
            throw new ArgumentException($"A body can be at most {MaxSize} voxels across, not {size}", nameof(size));

        Name = name;
        Size = size;
        VoxelScale = voxelScale;
        SpinSpeed = spinSpeed;

        _chunksPerAxis = size / ChunkSize;
        int chunks = _chunksPerAxis * _chunksPerAxis * _chunksPerAxis;

        _parts = new byte[]?[chunks];
        _uniform = new byte[chunks];
        _shaped = new int[chunks];
        _chunkDirty = new bool[chunks];
        _gridCenter = new Vector3(size * 0.5f);

        MarkAllDirty();
    }

    public void Advance(float dt) => Spin = (Spin + SpinSpeed * dt) % MathF.Tau;

    public bool IsChunkDirty(int chunkIndex) => _chunkDirty[chunkIndex];

    /// <summary>Sub-chunks waiting to be remeshed; at 0 a renderer passes the body by without going through them</summary>
    public int DirtyChunkCount => _dirtyChunks;

    public void MarkChunkClean(int chunkIndex)
    {
        if (!_chunkDirty[chunkIndex]) return;

        _chunkDirty[chunkIndex] = false;
        _dirtyChunks--;
    }

    /// <summary>
    /// Called before the body's voxels change. A renderer whose workers are reading the body puts
    /// its "stop and wait" here, so that nothing changes under them; null while nobody reads.
    /// </summary>
    internal Action? Changing { get; set; }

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
        return BlockAt(x, y, z);
    }

    public void Set(int x, int y, int z, byte id)
    {
        if (!InBounds(x, y, z)) return;
        if (BlockAt(x, y, z) == id) return;

        Changing?.Invoke();
        PutBlock(x, y, z, id);
        Unshape(x, y, z); // a new block starts whole, as in the world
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
        if (!BlockRegistry.IsSolid(BlockAt(x, y, z))) return;

        Changing?.Invoke();

        if (SubVoxels.IsEmpty(field))
        {
            PutBlock(x, y, z, BlockRegistry.Air);
            Unshape(x, y, z);
        }
        else if (SubVoxels.IsFull(field)) Unshape(x, y, z);
        else Shape(x, y, z, field);

        MarkDirtyAround(x, y, z, x, y, z);
    }

    /// <summary>For the mesher: every shaped voxel, keyed like <see cref="Coordinates"/> expects</summary>
    internal IReadOnlyDictionary<int, byte[]> Refinements => _refinements;

    internal (int X, int Y, int Z) Coordinates(int index)
        => (index % Size, index / (Size * Size), index / Size % Size);

    /// <summary>Remesh everything, for instance because the look changed</summary>
    public void MarkAllDirty()
    {
        Array.Fill(_chunkDirty, true);
        _dirtyChunks = _chunkDirty.Length;
    }

    /// <summary>
    /// The blocks of a run of voxels along x, starting at (x, y, z), for the mesher; whatever lies
    /// outside the grid reads as air. A run is copied sub-chunk by sub-chunk rather than voxel by
    /// voxel.
    /// </summary>
    internal void CopyRow(int x, int y, int z, Span<byte> destination)
    {
        if (y < 0 || y >= Size || z < 0 || z >= Size)
        {
            destination.Clear();
            return;
        }

        int written = 0;
        while (written < destination.Length)
        {
            int at = x + written;
            int left = destination.Length - written;

            if (at < 0 || at >= Size)
            {
                int outside = at < 0 ? Math.Min(-at, left) : left;
                destination.Slice(written, outside).Clear();
                written += outside;
                continue;
            }

            int count = Math.Min(left, Math.Min(ChunkSize - (at & ChunkMask), Size - at));
            int part = PartOf(at, y, z);
            byte[]? blocks = _parts[part];
            Span<byte> target = destination.Slice(written, count);

            if (blocks == null) target.Fill(_uniform[part]);
            else blocks.AsSpan(InPart(at, y, z), count).CopyTo(target);

            written += count;
        }
    }

    /// <summary>Bytes the body's blocks and shaped voxels take: only sub-chunks in which blocks mix hold an array</summary>
    public long MemoryBytes => (long)AllocatedParts * ChunkVolume + (long)_refinements.Count * SubVoxels.CellCount;

    /// <summary>Sub-chunks that hold an array rather than one value; what the grid actually costs</summary>
    internal int AllocatedParts => _allocatedParts;

    /// <summary>
    /// Does the sub-chunk of this voxel, or one right next to it, hold shaped voxels? Only then
    /// does a mesher have any to look up among all those of the body.
    /// </summary>
    internal bool HasShapesNear(int x, int y, int z)
    {
        int chunkX = x >> ChunkShift;
        int chunkY = y >> ChunkShift;
        int chunkZ = z >> ChunkShift;

        for (int ny = Math.Max(0, chunkY - 1); ny <= Math.Min(_chunksPerAxis - 1, chunkY + 1); ny++)
        for (int nz = Math.Max(0, chunkZ - 1); nz <= Math.Min(_chunksPerAxis - 1, chunkZ + 1); nz++)
        for (int nx = Math.Max(0, chunkX - 1); nx <= Math.Min(_chunksPerAxis - 1, chunkX + 1); nx++)
            if (_shaped[nx + _chunksPerAxis * (nz + _chunksPerAxis * ny)] > 0) return true;

        return false;
    }

    /// <summary>
    /// Can no surface run through the sub-chunk of this voxel? True when it and all the sub-chunks
    /// around it are one block throughout, without shaped voxels, and alike air or alike solid:
    /// a mesher has nothing to find there. Outside the grid counts as air.
    /// </summary>
    internal bool IsSurfaceFree(int x, int y, int z)
    {
        int part = PartOf(x, y, z);
        if (_parts[part] != null || _shaped[part] > 0) return false;

        bool solid = BlockRegistry.IsSolid(_uniform[part]);
        int chunkX = x >> ChunkShift;
        int chunkY = y >> ChunkShift;
        int chunkZ = z >> ChunkShift;

        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int nx = chunkX + dx;
            int ny = chunkY + dy;
            int nz = chunkZ + dz;

            if (nx < 0 || ny < 0 || nz < 0 || nx >= _chunksPerAxis || ny >= _chunksPerAxis || nz >= _chunksPerAxis)
            {
                if (solid) return false; // solid up to the edge of the grid: that edge is a surface
                continue;
            }

            int neighbour = nx + _chunksPerAxis * (nz + _chunksPerAxis * ny);
            if (_parts[neighbour] != null || _shaped[neighbour] > 0) return false;
            if (BlockRegistry.IsSolid(_uniform[neighbour]) != solid) return false;
        }

        return true;
    }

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
        if (!BlockRegistry.IsSolid(BlockAt(x, y, z))) return false;
        if (!_refinements.TryGetValue(Index(x, y, z), out byte[]? field)) return true;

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
            if (!BlockRegistry.IsSolid(BlockAt(x, y, z))) continue;

            var corner = new Vector3(x, y, z);
            if (!BoxMeetsCube(center, axisX, axisY, axisZ, corner + new Vector3(0.5f), 0.5f)) continue;
            if (!_refinements.TryGetValue(Index(x, y, z), out byte[]? field)) return true;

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
    /// the same place, so nothing is resampled, in a grid cut down to the sub-chunks that hold
    /// something. Voxels the volume's faces cut through keep only their inside part, at sub-voxel
    /// precision, within <paramref name="preciseReach"/> metres of the eye; further out each goes
    /// whole to the side its centre is on. Null when nothing solid lies inside.
    /// <paramref name="onFaces"/> is given every voxel of the copy that one of the volume's
    /// faces went through, in the copy's own grid.
    /// </summary>
    public VoxelBody? CopyInside(FrustumVolume volume, float preciseReach = float.PositiveInfinity, CellSet? onFaces = null)
    {
        var parts = new Dictionary<(int X, int Y, int Z), Part>();
        var shaped = new List<ShapedVoxel>();

        ForEachPartIn(volume, (int part, int originX, int originY, int originZ, ref RowCutter rows) =>
        {
            byte[]? blocks = _parts[part];
            byte uniform = _uniform[part];
            bool shapes = _shaped[part] > 0;
            var place = (originX >> ChunkShift, originY >> ChunkShift, originZ >> ChunkShift);

            // Inside as a whole: the sub-chunk comes along as it is, and one of nothing but rock
            // stays the single block it was
            if (rows.Inside && !shapes)
            {
                if (blocks == null) parts[place] = new Part(null, uniform);
                else if (blocks.AsSpan().IndexOfAnyExcept(BlockRegistry.Air) >= 0) parts[place] = new Part((byte[])blocks.Clone(), BlockRegistry.Air);
                return;
            }

            byte[]? copy = null;

            rows.Walk(
                (x, y, z, count) =>
                {
                    int at = InPart(x, y, z);

                    if (blocks == null)
                    {
                        Array.Fill(copy ??= new byte[ChunkVolume], uniform, at, count);
                    }
                    else
                    {
                        if (blocks.AsSpan(at, count).IndexOfAnyExcept(BlockRegistry.Air) < 0) return;
                        Array.Copy(blocks, at, copy ??= new byte[ChunkVolume], at, count);
                    }

                    if (!shapes) return;

                    for (int i = 0; i < count; i++)
                        if (_refinements.TryGetValue(Index(originX + x + i, originY + y, originZ + z), out byte[]? field))
                            shaped.Add(new ShapedVoxel(originX + x + i, originY + y, originZ + z, field));
                },
                (x, y, z) =>
                {
                    int at = InPart(x, y, z);
                    byte id = blocks != null ? blocks[at] : uniform;
                    if (!BlockRegistry.IsSolid(id)) return;

                    (int gridX, int gridY, int gridZ) = (originX + x, originY + y, originZ + z);
                    byte[]? field = null;
                    if (shapes) _refinements.TryGetValue(Index(gridX, gridY, gridZ), out field);

                    Vector3 center = ToWorld(new Vector3(gridX + 0.5f, gridY + 0.5f, gridZ + 0.5f));
                    if (VolumeCut.WholeBeyondReach(volume, center, preciseReach, out bool inside))
                    {
                        if (!inside) return;
                    }
                    else
                    {
                        field = ClipVoxel(field, volume, gridX, gridY, gridZ, keepInside: true);
                        if (SubVoxels.IsEmpty(field)) return;
                        if (SubVoxels.IsFull(field)) field = null;
                    }

                    (copy ??= new byte[ChunkVolume])[at] = id;
                    if (field != null) shaped.Add(new ShapedVoxel(gridX, gridY, gridZ, field));

                    onFaces?.Add(gridX, gridY, gridZ);
                });

            if (copy != null) parts[place] = new Part(copy, BlockRegistry.Air);
        });

        VoxelBody? body = FromParts(Name, parts, shaped, this);

        // The copy's grid starts at one of this grid's sub-chunks: whole cubes further on
        if (body != null)
            onFaces?.ShiftByCubes(
                (ColorOrigin.X - body.ColorOrigin.X) / ChunkSize,
                (ColorOrigin.Y - body.ColorOrigin.Y) / ChunkSize,
                (ColorOrigin.Z - body.ColorOrigin.Z) / ChunkSize);

        return body;
    }

    /// <summary>A sub-chunk on its way into a new body: its blocks, or null and the one block it consists of</summary>
    internal readonly record struct Part(byte[]? Blocks, byte Uniform);

    /// <summary>A shaped voxel on its way into a new body: where it sat in the grid it came from, and its sub-voxel field</summary>
    internal readonly record struct ShapedVoxel(int X, int Y, int Z, byte[] Field);

    /// <summary>
    /// A body made of whole sub-chunks: <paramref name="parts"/> by their place in the grid they
    /// came from, counted in sub-chunks, each laid out like a sub-chunk of a body, and the shaped
    /// voxels among them. The new grid is the smallest cube of sub-chunks that holds them all, on
    /// the same lattice, in the same place and with the same colours. <paramref name="source"/>
    /// is the body they came from, or null for the world, whose lattice is its axes at one metre.
    /// Null when there are no parts.
    /// </summary>
    internal static VoxelBody? FromParts(string name, Dictionary<(int X, int Y, int Z), Part> parts,
        List<ShapedVoxel> shaped, VoxelBody? source)
    {
        if (parts.Count == 0) return null;

        var min = (X: int.MaxValue, Y: int.MaxValue, Z: int.MaxValue);
        var max = (X: int.MinValue, Y: int.MinValue, Z: int.MinValue);
        foreach ((int x, int y, int z) in parts.Keys)
        {
            min = (Math.Min(min.X, x), Math.Min(min.Y, y), Math.Min(min.Z, z));
            max = (Math.Max(max.X, x), Math.Max(max.Y, y), Math.Max(max.Z, z));
        }

        int chunks = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)) + 1;
        int size = chunks * ChunkSize;
        var origin = (X: min.X * ChunkSize, Y: min.Y * ChunkSize, Z: min.Z * ChunkSize);

        // The new grid's centre, in the coordinates the parts came with
        Vector3 centre = new Vector3(origin.X, origin.Y, origin.Z) + new Vector3(size * 0.5f);

        VoxelBody body = source == null
            ? new VoxelBody(name, size, 1f)
            {
                Position = centre,
                ColorOrigin = origin,
                WorldShade = true,
            }
            : new VoxelBody(name, size, source.VoxelScale, source.SpinSpeed)
            {
                Position = source.ToWorld(centre),
                Spin = source.Spin,
                Orientation = source.Orientation,
                ColorOrigin = (source.ColorOrigin.X + origin.X, source.ColorOrigin.Y + origin.Y, source.ColorOrigin.Z + origin.Z),
                WorldShade = source.WorldShade,
            };

        foreach (((int x, int y, int z), Part taken) in parts)
        {
            int part = x - min.X + chunks * (z - min.Z + chunks * (y - min.Y));
            body._parts[part] = taken.Blocks;
            body._uniform[part] = taken.Uniform;
            if (taken.Blocks != null) body._allocatedParts++;

            body.Holds(part);
            body.Compact(part);
        }

        foreach (ShapedVoxel voxel in shaped)
            body.Shape(voxel.X - origin.X, voxel.Y - origin.Y, voxel.Z - origin.Z, voxel.Field);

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
        bool announced = false;

        ForEachPartIn(volume, (int part, int originX, int originY, int originZ, ref RowCutter rows) =>
        {
            if (!announced)
            {
                Changing?.Invoke();
                announced = true;
            }

            // Inside as a whole: the sub-chunk goes in one step, however many voxels it holds
            if (rows.Inside)
            {
                int cleared = ClearPart(part);
                if (cleared == 0) return;

                changed += cleared;
                MarkDirtyAround(originX, originY, originZ, originX + ChunkMask, originY + ChunkMask, originZ + ChunkMask);
                return;
            }

            // What changed in this sub-chunk; one box around the whole carve would have a body a
            // kilometre long remesh its every sub-chunk for a cut through one end
            int before = changed;
            var low = (X: int.MaxValue, Y: int.MaxValue, Z: int.MaxValue);
            var high = (X: int.MinValue, Y: int.MinValue, Z: int.MinValue);

            rows.Walk(
                (x, y, z, count) =>
                {
                    (int gridX, int gridY, int gridZ) = (originX + x, originY + y, originZ + z);

                    int cleared = ClearRun(part, gridX, gridY, gridZ, count);
                    if (cleared == 0) return;

                    changed += cleared;
                    low = (Math.Min(low.X, gridX), Math.Min(low.Y, gridY), Math.Min(low.Z, gridZ));
                    high = (Math.Max(high.X, gridX + count - 1), Math.Max(high.Y, gridY), Math.Max(high.Z, gridZ));
                },
                (x, y, z) =>
                {
                    (int gridX, int gridY, int gridZ) = (originX + x, originY + y, originZ + z);
                    if (!BlockRegistry.IsSolid(BlockAt(gridX, gridY, gridZ))) return;

                    Vector3 center = ToWorld(new Vector3(gridX + 0.5f, gridY + 0.5f, gridZ + 0.5f));
                    bool whole = VolumeCut.WholeBeyondReach(volume, center, preciseReach, out bool inside);
                    if (whole && !inside) return;

                    changed++;
                    low = (Math.Min(low.X, gridX), Math.Min(low.Y, gridY), Math.Min(low.Z, gridZ));
                    high = (Math.Max(high.X, gridX), Math.Max(high.Y, gridY), Math.Max(high.Z, gridZ));

                    if (!whole)
                    {
                        _refinements.TryGetValue(Index(gridX, gridY, gridZ), out byte[]? existing);
                        byte[] rest = ClipVoxel(existing, volume, gridX, gridY, gridZ, keepInside: false);

                        if (SubVoxels.IsFull(rest))
                        {
                            Unshape(gridX, gridY, gridZ);
                            return;
                        }

                        if (!SubVoxels.IsEmpty(rest))
                        {
                            Shape(gridX, gridY, gridZ, rest);
                            return;
                        }
                    }

                    PutBlock(gridX, gridY, gridZ, BlockRegistry.Air);
                    Unshape(gridX, gridY, gridZ);
                });

            if (changed == before) return;

            // A sub-chunk the carve emptied goes back to costing nothing
            Compact(part);
            MarkDirtyAround(low.X, low.Y, low.Z, high.X, high.Y, high.Z);
        });

        return changed;
    }

    /// <summary>
    /// Sub-chunks of a body as they were at one moment: what <see cref="Keep"/> held on to, for
    /// <see cref="Restore"/> to put back
    /// </summary>
    public sealed class KeptParts
    {
        internal readonly List<(int Part, byte[]? Blocks, byte Uniform)> Parts = new();
        internal readonly List<(int Index, byte[] Field)> Shapes = new();

        /// <summary>Bytes of blocks and shapes held here</summary>
        public long MemoryBytes { get; internal set; }
    }

    /// <summary>
    /// Holds on to everything <see cref="CarveInside"/> can change for <paramref name="volume"/>:
    /// every sub-chunk with something solid in it that the volume reaches into, as it is now.
    /// Null when it reaches none. <see cref="Restore"/> puts them back voxel for voxel and shape
    /// for shape.
    /// </summary>
    public KeptParts? Keep(FrustumVolume volume)
    {
        KeptParts? kept = null;
        bool shapes = false;

        ForEachPartIn(volume, (int part, int originX, int originY, int originZ, ref RowCutter rows) =>
        {
            kept ??= new KeptParts();
            kept.Parts.Add((part, (byte[]?)_parts[part]?.Clone(), _uniform[part]));
            kept.MemoryBytes += _parts[part]?.Length ?? 0;

            shapes |= _shaped[part] > 0;
        });

        if (kept == null || !shapes) return kept;

        var held = new HashSet<int>();
        foreach ((int part, _, _) in kept.Parts) held.Add(part);

        foreach ((int index, byte[] field) in _refinements)
        {
            (int x, int y, int z) = Coordinates(index);
            if (!held.Contains(PartOf(x, y, z))) continue;

            kept.Shapes.Add((index, field));
            kept.MemoryBytes += SubVoxels.CellCount;
        }

        return kept;
    }

    /// <summary>
    /// Puts the sub-chunks <see cref="Keep"/> held on to back as they were, whatever became of
    /// them since and wherever the body has moved to, and has them meshed again
    /// </summary>
    public void Restore(KeptParts kept)
    {
        Changing?.Invoke();

        var held = new HashSet<int>();
        bool shapes = false;

        foreach ((int part, byte[]? blocks, byte uniform) in kept.Parts)
        {
            held.Add(part);
            shapes |= _shaped[part] > 0;

            if (_parts[part] != null) _allocatedParts--;
            if (blocks != null) _allocatedParts++;

            // A copy again: the sub-chunk is carved in place, and what was kept may be put back once more
            _parts[part] = (byte[]?)blocks?.Clone();
            _uniform[part] = uniform;
        }

        if (shapes)
        {
            foreach (int index in _refinements.Keys.ToArray())
            {
                (int x, int y, int z) = Coordinates(index);
                if (held.Contains(PartOf(x, y, z))) Unshape(x, y, z);
            }
        }

        foreach ((int index, byte[] field) in kept.Shapes)
        {
            (int x, int y, int z) = Coordinates(index);
            Shape(x, y, z, field);
        }

        foreach ((int part, _, _) in kept.Parts)
        {
            (int x, int y, int z) = ChunkOrigin(part);
            MarkDirtyAround(x, y, z, x + ChunkMask, y + ChunkMask, z + ChunkMask);
        }
    }

    private delegate void PartInVolume(int part, int originX, int originY, int originZ, ref RowCutter rows);

    /// <summary>
    /// Every sub-chunk with something solid in it that the volume reaches into: its index, the
    /// voxel coordinate of its lower corner, and its rows sorted against the volume. With
    /// <paramref name="beyond"/> the volume's faces count that many voxels thicker on either
    /// side: voxels that far from a face are still "on" it.
    /// </summary>
    private void ForEachPartIn(FrustumVolume volume, PartInVolume visit, float beyond = 0f)
    {
        // A body the volume does not come near is not worth walking through: what counts is
        // the ball around the sub-chunks that hold something, not the one around its grid,
        // which for a long piece of terrain is many times that
        Vector3 low = new Vector3(_heldLow.X, _heldLow.Y, _heldLow.Z) * ChunkSize;
        Vector3 high = new Vector3(_heldHigh.X + 1, _heldHigh.Y + 1, _heldHigh.Z + 1) * ChunkSize;
        Vector3 middle = ToWorld((low + high) * 0.5f);
        float around = (Vector3.Distance(low, high) * 0.5f + beyond) * VoxelScale;

        if (volume.SignedDistance(middle) < -around) return;
        Vector3 nearest = Vector3.Clamp(middle, volume.Bounds.Min, volume.Bounds.Max);
        if (Vector3.DistanceSquared(nearest, middle) > around * around) return;

        (Vector3 min, Vector3 max) = LocalBounds(volume.Corners);

        if (beyond > 0f)
        {
            min = Vector3.Max(min - new Vector3(beyond), Vector3.Zero);
            max = Vector3.Min(max + new Vector3(beyond), new Vector3(Size - 0.001f));
        }

        Vector3 stepX = DirectionToWorld(Vector3.UnitX) * VoxelScale;
        Vector3 stepY = DirectionToWorld(Vector3.UnitY) * VoxelScale;
        Vector3 stepZ = DirectionToWorld(Vector3.UnitZ) * VoxelScale;
        float margin = (VolumeCut.HalfDiagonal + beyond) * VoxelScale;
        Span<float> scratch = stackalloc float[RowCutter.ScratchLength];

        (int fromX, int toX) = (Math.Max((int)min.X >> ChunkShift, _heldLow.X), Math.Min((int)max.X >> ChunkShift, _heldHigh.X));
        (int fromY, int toY) = (Math.Max((int)min.Y >> ChunkShift, _heldLow.Y), Math.Min((int)max.Y >> ChunkShift, _heldHigh.Y));
        (int fromZ, int toZ) = (Math.Max((int)min.Z >> ChunkShift, _heldLow.Z), Math.Min((int)max.Z >> ChunkShift, _heldHigh.Z));

        for (int chunkY = fromY; chunkY <= toY; chunkY++)
        for (int chunkZ = fromZ; chunkZ <= toZ; chunkZ++)
        for (int chunkX = fromX; chunkX <= toX; chunkX++)
        {
            int part = chunkX + _chunksPerAxis * (chunkZ + _chunksPerAxis * chunkY);
            if (_parts[part] == null && !BlockRegistry.IsSolid(_uniform[part])) continue;

            (int x, int y, int z) = (chunkX * ChunkSize, chunkY * ChunkSize, chunkZ * ChunkSize);
            Vector3 first = ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));

            var rows = new RowCutter(volume, first, stepX, stepY, stepZ, ChunkSize, margin, scratch);
            if (!rows.Outside) visit(part, x, y, z, ref rows);
        }
    }

    /// <summary>Turns a whole sub-chunk to air, shapes and all, without touching its voxels one by one. Returns how many were solid.</summary>
    private int ClearPart(int part)
    {
        byte[]? blocks = _parts[part];
        int solid = blocks == null
            ? BlockRegistry.IsSolid(_uniform[part]) ? ChunkVolume : 0
            : ChunkVolume - blocks.AsSpan().Count(BlockRegistry.Air);

        if (blocks != null) _allocatedParts--;
        _parts[part] = null;
        _uniform[part] = BlockRegistry.Air;

        if (_shaped[part] > 0)
        {
            foreach (int index in _refinements.Keys.ToArray())
            {
                (int x, int y, int z) = Coordinates(index);
                if (PartOf(x, y, z) == part) _refinements.Remove(index);
            }

            _shaped[part] = 0;
        }

        return solid;
    }

    /// <summary>
    /// Turns a run of voxels along x inside one sub-chunk to air, shapes and all. Returns how many
    /// of them were solid; none, and nothing is allocated for it.
    /// </summary>
    private int ClearRun(int part, int x, int y, int z, int count)
    {
        byte[]? blocks = _parts[part];
        int start = InPart(x, y, z);
        int solid;

        if (blocks == null)
        {
            if (!BlockRegistry.IsSolid(_uniform[part])) return 0;

            blocks = Materialize(part);
            solid = count;
        }
        else
        {
            solid = count - blocks.AsSpan(start, count).Count(BlockRegistry.Air);
            if (solid == 0) return 0;
        }

        Array.Clear(blocks, start, count);

        if (_shaped[part] > 0)
            for (int i = 0; i < count; i++)
                Unshape(x + i, y, z);

        return solid;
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

        Changing?.Invoke();

        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            byte block = BlockAt(x, y, z);
            if (!BlockRegistry.IsSolid(block)) continue;

            var voxelCenter = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            if (Vector3.DistanceSquared(voxelCenter, center) > radius * radius) continue;

            PutBlock(x, y, z, BlockRegistry.Air);
            Unshape(x, y, z);
            removed++;
            if (block == watchMaterial) watchedRemoved++;

            if (report != null && removed % reportEvery == 0) report(ToWorld(voxelCenter), block);
        }

        if (removed > 0) MarkDirtyAround(minX, minY, minZ, maxX, maxY, maxZ);
        return removed;
    }

    /// <summary>
    /// Is no solid voxel left? Told from the sub-chunks rather than by counting voxels: a carve
    /// lets go of every sub-chunk it emptied, so as a rule there is nothing to look through.
    /// </summary>
    public bool IsEmpty
    {
        get
        {
            for (int part = 0; part < _parts.Length; part++)
            {
                byte[]? blocks = _parts[part];

                if (blocks == null ? BlockRegistry.IsSolid(_uniform[part]) : blocks.AsSpan().IndexOfAnyExcept(BlockRegistry.Air) >= 0)
                    return false;
            }

            return true;
        }
    }

    public int CountSolid()
    {
        int solid = 0;

        for (int part = 0; part < _parts.Length; part++)
        {
            byte[]? blocks = _parts[part];
            if (blocks == null)
            {
                if (BlockRegistry.IsSolid(_uniform[part])) solid += ChunkVolume;
                continue;
            }

            foreach (byte block in blocks)
                if (BlockRegistry.IsSolid(block)) solid++;
        }

        return solid;
    }

    /// <summary>
    /// Fill the body as a sphere. <paramref name="roughness"/> ruffles the surface with 3D noise,
    /// <paramref name="crustDepth"/> is the thickness of the crust in voxels; below it the core
    /// material shows through as soon as something is taken off.
    /// </summary>
    public void FillSphere(float radiusVoxels, byte crust, byte core, int seed, float roughness = 0.12f, int crustDepth = 4)
    {
        Changing?.Invoke();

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

        // One row of sub-chunks per task, so every sub-chunk is written by a single thread
        Parallel.For(0, _chunksPerAxis * _chunksPerAxis, strip =>
        {
            int firstY = strip / _chunksPerAxis * ChunkSize;
            int firstZ = strip % _chunksPerAxis * ChunkSize;

            for (int y = firstY; y < firstY + ChunkSize; y++)
            for (int z = firstZ; z < firstZ + ChunkSize; z++)
            for (int x = 0; x < Size; x++)
            {
                var voxel = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
                float distance = Vector3.Distance(voxel, _gridCenter);

                if (distance > highestSurface) continue;

                if (distance <= deepestSurface - crustDepth)
                {
                    PutBlock(x, y, z, core);
                    continue;
                }

                // Two scales of noise: the coarse one shapes basins and ridges, the fine one breaks up
                // the concentric terraces a voxelised sphere would otherwise show as tree rings
                float coarse = Noise.Fbm3D(x * frequency, y * frequency, z * frequency, seed, 4, 0.5f, 2f) - 0.5f;
                float fine = Noise.Fbm3D(x * fineFrequency, y * fineFrequency, z * fineFrequency, seed + 777, 2, 0.5f, 2f) - 0.5f;

                float bumps = coarse * 0.78f + fine * 0.36f;
                float surface = radiusVoxels * (1f + bumps * roughness * 2f);

                if (distance > surface) continue;

                PutBlock(x, y, z, distance > surface - crustDepth ? crust : core);
            }
        });

        // Deep down the sub-chunks came out as nothing but core, and those need no array
        for (int part = 0; part < _parts.Length; part++) Compact(part);

        MarkAllDirty();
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
        {
            int chunk = cx + _chunksPerAxis * (cz + _chunksPerAxis * cy);
            if (_chunkDirty[chunk]) continue;

            _chunkDirty[chunk] = true;
            _dirtyChunks++;
        }
    }

    private bool InBounds(int x, int y, int z)
        => x >= 0 && x < Size && y >= 0 && y < Size && z >= 0 && z < Size;

    private int Index(int x, int y, int z) => x + Size * (z + Size * y);

    /// <summary>The sub-chunk a voxel inside the grid lies in</summary>
    private int PartOf(int x, int y, int z)
        => (x >> ChunkShift) + _chunksPerAxis * ((z >> ChunkShift) + _chunksPerAxis * (y >> ChunkShift));

    /// <summary>Where a voxel sits in its sub-chunk's array</summary>
    private static int InPart(int x, int y, int z)
        => (x & ChunkMask) + ChunkSize * ((z & ChunkMask) + ChunkSize * (y & ChunkMask));

    /// <summary>The block of a voxel inside the grid</summary>
    private byte BlockAt(int x, int y, int z)
    {
        int part = PartOf(x, y, z);
        byte[]? blocks = _parts[part];
        return blocks == null ? _uniform[part] : blocks[InPart(x, y, z)];
    }

    private void PutBlock(int x, int y, int z, byte id)
    {
        int part = PartOf(x, y, z);
        byte[]? blocks = _parts[part];

        if (blocks == null)
        {
            if (_uniform[part] == id) return; // already that block, nothing to allocate for
            blocks = Materialize(part);
        }

        blocks[InPart(x, y, z)] = id;
    }

    private byte[] Materialize(int part)
    {
        var blocks = new byte[ChunkVolume];
        if (_uniform[part] != BlockRegistry.Air) Array.Fill(blocks, _uniform[part]);

        _parts[part] = blocks;
        _allocatedParts++;
        Holds(part);
        return blocks;
    }

    /// <summary>A sub-chunk comes to hold something: the box of those that do takes it in</summary>
    private void Holds(int part)
    {
        int x = part % _chunksPerAxis;
        int z = part / _chunksPerAxis % _chunksPerAxis;
        int y = part / (_chunksPerAxis * _chunksPerAxis);

        _heldLow = (Math.Min(_heldLow.X, x), Math.Min(_heldLow.Y, y), Math.Min(_heldLow.Z, z));
        _heldHigh = (Math.Max(_heldHigh.X, x), Math.Max(_heldHigh.Y, y), Math.Max(_heldHigh.Z, z));
    }

    /// <summary>Lets go of a sub-chunk's array once every block in it is the same</summary>
    private void Compact(int part)
    {
        byte[]? blocks = _parts[part];
        if (blocks == null) return;

        byte first = blocks[0];
        if (blocks.AsSpan().IndexOfAnyExcept(first) >= 0) return;

        _parts[part] = null;
        _uniform[part] = first;
        _allocatedParts--;
    }

    private void Shape(int x, int y, int z, byte[] field)
    {
        int index = Index(x, y, z);
        if (!_refinements.ContainsKey(index)) _shaped[PartOf(x, y, z)]++;

        _refinements[index] = field;
    }

    private void Unshape(int x, int y, int z)
    {
        if (_refinements.Remove(Index(x, y, z))) _shaped[PartOf(x, y, z)]--;
    }
}
