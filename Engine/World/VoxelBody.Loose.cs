using System.Numerics;
using VoxelEngine.MathTools;

namespace VoxelEngine.World;

/// <summary>
/// What finding loose parts and letting them fall needs of a body: its voxels near a cut, a
/// part of it taken out as a body of its own, and its underside to feel the ground with
/// </summary>
public sealed partial class VoxelBody
{
    /// <summary>
    /// The box in the world that holds every solid voxel of the body, to the sub-chunk: far
    /// tighter than the bounding sphere for a piece of terrain, whose grid is mostly air
    /// </summary>
    public (Vector3 Min, Vector3 Max) WorldReach()
    {
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);

        // Only where anything ever was: of a long piece's grid that is a small corner
        for (int chunkY = _heldLow.Y; chunkY <= _heldHigh.Y; chunkY++)
        for (int chunkZ = _heldLow.Z; chunkZ <= _heldHigh.Z; chunkZ++)
        for (int chunkX = _heldLow.X; chunkX <= _heldHigh.X; chunkX++)
        {
            int part = chunkX + _chunksPerAxis * (chunkZ + _chunksPerAxis * chunkY);
            if (_parts[part] == null && !BlockRegistry.IsSolid(_uniform[part])) continue;

            var corner = new Vector3(chunkX, chunkY, chunkZ) * ChunkSize;
            low = Vector3.Min(low, corner);
            high = Vector3.Max(high, corner + new Vector3(ChunkSize));
        }

        if (low.X > high.X) return (Position, Position);

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);

        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 point = ToWorld(new Vector3(
                (corner & 1) == 0 ? low.X : high.X,
                (corner & 2) == 0 ? low.Y : high.Y,
                (corner & 4) == 0 ? low.Z : high.Z));

            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }

        return (min, max);
    }

    /// <summary>
    /// Adds to <paramref name="voxels"/> every solid voxel within <paramref name="beyond"/>
    /// voxels of a face of <paramref name="volume"/>, on either side of it: what stood next to
    /// something the volume took away, or stands next to something it brought. With
    /// <paramref name="inside"/> also every solid voxel further in.
    /// </summary>
    public void NearFaces(FrustumVolume volume, float beyond, CellSet voxels, bool inside = false)
    {
        ForEachPartIn(volume, (int part, int originX, int originY, int originZ, ref RowCutter rows) =>
        {
            // No face comes near this sub-chunk
            if (rows.Inside && !inside) return;

            byte[]? blocks = _parts[part];
            byte uniform = _uniform[part];

            rows.Walk(
                (x, y, z, count) =>
                {
                    if (!inside) return;

                    for (int i = 0; i < count; i++) Add(x + i, y, z);
                },
                Add);

            void Add(int x, int y, int z)
            {
                byte id = blocks != null ? blocks[InPart(x, y, z)] : uniform;
                if (BlockRegistry.IsSolid(id)) voxels.Add(originX + x, originY + y, originZ + z);
            }
        }, beyond);
    }

    /// <summary>Adds every solid voxel of the body to <paramref name="voxels"/>; for a small body, a large one has too many to name</summary>
    public void AddSolid(CellSet voxels)
    {
        for (int part = 0; part < _parts.Length; part++)
        {
            byte[]? blocks = _parts[part];
            if (blocks == null && !BlockRegistry.IsSolid(_uniform[part])) continue;

            (int originX, int originY, int originZ) = ChunkOrigin(part);

            for (int y = 0; y < ChunkSize; y++)
            for (int z = 0; z < ChunkSize; z++)
            for (int x = 0; x < ChunkSize; x++)
                if (blocks == null || blocks[x + ChunkSize * (z + ChunkSize * y)] != BlockRegistry.Air)
                    voxels.Add(originX + x, originY + y, originZ + z);
        }
    }

    /// <summary>
    /// A body of exactly these voxels of this one, on the same lattice and in the same place,
    /// with their shapes and colours. This body is left as it is. Null when none of them is solid.
    /// </summary>
    public VoxelBody? CopyOut(CellSet voxels)
    {
        var parts = new Dictionary<(int X, int Y, int Z), Part>();
        var shaped = new List<ShapedVoxel>();

        foreach ((int X, int Y, int Z) cube in voxels.Cubes)
        {
            if (!TryPartOf(cube, out int part)) continue;

            byte[]? blocks = _parts[part];
            byte uniform = _uniform[part];
            bool shapes = _shaped[part] > 0;
            byte[]? copy = null;

            voxels.ForEachIn(cube, (x, y, z, at) =>
            {
                byte id = blocks != null ? blocks[at] : uniform;
                if (!BlockRegistry.IsSolid(id)) return;

                (copy ??= new byte[ChunkVolume])[at] = id;

                if (shapes && _refinements.TryGetValue(Index(x, y, z), out byte[]? field))
                    shaped.Add(new ShapedVoxel(x, y, z, field));
            });

            if (copy != null) parts[cube] = new Part(copy, BlockRegistry.Air);
        }

        return FromParts(Name, parts, shaped, this);
    }

    /// <summary>
    /// Takes these voxels out of the body, shapes and all, and has their sub-chunks meshed
    /// again. What is returned holds every sub-chunk it touched as it was:
    /// <see cref="Restore"/> puts them back.
    /// </summary>
    public KeptParts Clear(CellSet voxels)
    {
        Changing?.Invoke();

        var kept = new KeptParts();
        var held = new HashSet<int>();
        bool shapes = false;

        foreach ((int X, int Y, int Z) cube in voxels.Cubes)
        {
            if (!TryPartOf(cube, out int part)) continue;

            held.Add(part);
            kept.Parts.Add((part, (byte[]?)_parts[part]?.Clone(), _uniform[part]));
            kept.MemoryBytes += _parts[part]?.Length ?? 0;
            shapes |= _shaped[part] > 0;
        }

        if (shapes)
        {
            foreach ((int index, byte[] field) in _refinements)
            {
                (int x, int y, int z) = Coordinates(index);
                if (!held.Contains(PartOf(x, y, z))) continue;

                kept.Shapes.Add((index, field));
                kept.MemoryBytes += SubVoxels.CellCount;
            }
        }

        foreach ((int X, int Y, int Z) cube in voxels.Cubes)
        {
            if (!TryPartOf(cube, out int part)) continue;

            var low = (X: int.MaxValue, Y: int.MaxValue, Z: int.MaxValue);
            var high = (X: int.MinValue, Y: int.MinValue, Z: int.MinValue);

            voxels.ForEachIn(cube, (x, y, z, _) =>
            {
                if (BlockAt(x, y, z) == BlockRegistry.Air) return;

                PutBlock(x, y, z, BlockRegistry.Air);
                Unshape(x, y, z);

                low = (Math.Min(low.X, x), Math.Min(low.Y, y), Math.Min(low.Z, z));
                high = (Math.Max(high.X, x), Math.Max(high.Y, y), Math.Max(high.Z, z));
            });

            if (low.X > high.X) continue;

            Compact(part);
            MarkDirtyAround(low.X, low.Y, low.Z, high.X, high.Y, high.Z);
        }

        return kept;
    }

    /// <summary>The sub-chunk a cube of a <see cref="CellSet"/> is, if it lies in the grid at all</summary>
    private bool TryPartOf((int X, int Y, int Z) cube, out int part)
    {
        part = cube.X + _chunksPerAxis * (cube.Z + _chunksPerAxis * cube.Y);

        return cube.X >= 0 && cube.Y >= 0 && cube.Z >= 0 &&
               cube.X < _chunksPerAxis && cube.Y < _chunksPerAxis && cube.Z < _chunksPerAxis;
    }

    /// <summary>
    /// Does the body hold more voxels than that with anything solid to them? A voxel a cut left
    /// only a sliver of, without one solid cell, does not count: <see cref="Support"/> passes
    /// those over too. Counted only as far as it takes to say.
    /// </summary>
    public bool HoldsMoreThan(int voxels)
    {
        // With every cut voxel taken for a sliver there would still be more: no need to look at them
        int atMost = voxels + _refinements.Count;
        int solid = 0;

        for (int part = 0; part < _parts.Length && solid <= atMost; part++)
        {
            byte[]? blocks = _parts[part];

            if (blocks != null) solid += ChunkVolume - blocks.AsSpan().Count(BlockRegistry.Air);
            else if (BlockRegistry.IsSolid(_uniform[part])) solid += ChunkVolume;
        }

        if (solid > atMost) return true;
        if (solid <= voxels) return false;

        foreach (byte[] field in _refinements.Values)
            if (field.AsSpan().IndexOfAnyInRange(SubVoxels.Iso, byte.MaxValue) < 0) solid--;

        return solid > voxels;
    }

    /// <summary>
    /// For a body that stands upright: how many voxels straight down from a point in its grid
    /// the first solid lies, down to the cells of a cut voxel. 0 for a point in something
    /// solid, infinity with nothing solid within <paramref name="reach"/> voxels. The way
    /// down is one column of the grid, gone a voxel at a time, and a sub-chunk of nothing but
    /// air in one step.
    /// </summary>
    internal float ColumnBelow(Vector3 local, float reach)
    {
        int x = (int)MathF.Floor(local.X);
        int z = (int)MathF.Floor(local.Z);
        if (x < 0 || z < 0 || x >= Size || z >= Size) return float.PositiveInfinity;

        // Down to the voxel whose top is as far below as was asked, and no further
        int first = (int)MathF.Floor(local.Y);
        int lowest = Math.Max(0, (int)MathF.Ceiling(local.Y - reach) - 1);

        for (int y = Math.Min(first, Size - 1); y >= lowest;)
        {
            int part = PartOf(x, y, z);
            byte[]? blocks = _parts[part];

            if (blocks == null && !BlockRegistry.IsSolid(_uniform[part]))
            {
                y = (y & ~ChunkMask) - 1;
                continue;
            }

            if (!BlockRegistry.IsSolid(blocks == null ? _uniform[part] : blocks[InPart(x, y, z)]))
            {
                y--;
                continue;
            }

            float surface = y + 1;

            if (_shaped[part] > 0 && _refinements.TryGetValue(Index(x, y, z), out byte[]? field))
            {
                int cellX = Math.Min((int)((local.X - x) * SubVoxels.Divisions), SubVoxels.LowMask);
                int cellZ = Math.Min((int)((local.Z - z) * SubVoxels.Divisions), SubVoxels.LowMask);

                // In the voxel the point is in, from its own cell down; in one below, from the top
                int cell = y == first ? Math.Min((int)((local.Y - y) * SubVoxels.Divisions), SubVoxels.LowMask) : SubVoxels.LowMask;
                while (cell >= 0 && !SubVoxels.IsSolid(field, cellX, cell, cellZ)) cell--;

                if (cell < 0)
                {
                    y--;
                    continue;
                }

                surface = y + (cell + 1) * SubVoxels.CellSize;
            }

            float below = MathF.Max(0f, local.Y - surface);
            return below <= reach ? below : float.PositiveInfinity;
        }

        return float.PositiveInfinity;
    }

    /// <summary>
    /// The same for a body that is tilted, along <paramref name="down"/>, which is the world's
    /// way down in the body's grid: the way runs at a slant through the voxels, and is gone
    /// from one to the next, each where the way crosses into it, and in a cut voxel from cell
    /// to cell. What it finds is where the way enters the first solid, however thin the
    /// corner it meets.
    /// </summary>
    internal float SlantBelow(Vector3 local, Vector3 down, float reach)
    {
        // The stretch of the way that lies inside the grid at all
        float enters = 0f;
        float leaves = reach;

        for (int axis = 0; axis < 3; axis++)
        {
            float from = Axis(local, axis);
            float way = Axis(down, axis);

            if (MathF.Abs(way) < Level)
            {
                if (from < 0f || from >= Size) return float.PositiveInfinity;
                continue;
            }

            float one = -from / way;
            float other = (Size - from) / way;

            enters = MathF.Max(enters, MathF.Min(one, other));
            leaves = MathF.Min(leaves, MathF.Max(one, other));
        }

        if (enters > leaves) return float.PositiveInfinity;

        Vector3 start = local + down * enters;
        int x = Math.Clamp((int)MathF.Floor(start.X), 0, Size - 1);
        int y = Math.Clamp((int)MathF.Floor(start.Y), 0, Size - 1);
        int z = Math.Clamp((int)MathF.Floor(start.Z), 0, Size - 1);

        (int stepX, float nextX, float perX) = Crossing(local.X, down.X, x);
        (int stepY, float nextY, float perY) = Crossing(local.Y, down.Y, y);
        (int stepZ, float nextZ, float perZ) = Crossing(local.Z, down.Z, z);

        float at = enters;

        while (true)
        {
            float until = MathF.Min(MathF.Min(nextX, nextY), MathF.Min(nextZ, leaves));
            int part = PartOf(x, y, z);
            byte[]? blocks = _parts[part];

            if (BlockRegistry.IsSolid(blocks == null ? _uniform[part] : blocks[InPart(x, y, z)]))
            {
                if (_shaped[part] == 0 || !_refinements.TryGetValue(Index(x, y, z), out byte[]? field)) return at;

                Vector3 inVoxel = (local + down * at - new Vector3(x, y, z)) * SubVoxels.Divisions;
                float cells = CellsAlong(field, inVoxel, down);

                // A cell past the end of the way is as good as none
                float met = at + cells * SubVoxels.CellSize;
                if (cells >= 0f) return met <= reach ? met : float.PositiveInfinity;
            }

            if (until >= leaves) return float.PositiveInfinity;

            at = until;

            if (nextX <= nextY && nextX <= nextZ)
            {
                x += stepX;
                nextX += perX;
            }
            else if (nextY <= nextZ)
            {
                y += stepY;
                nextY += perY;
            }
            else
            {
                z += stepZ;
                nextZ += perZ;
            }

            if (!InBounds(x, y, z)) return float.PositiveInfinity;
        }
    }

    /// <summary>A way that runs this level along an axis never crosses from one voxel to the next on it</summary>
    private const float Level = 1e-9f;

    /// <summary>
    /// How far along a way through a cut voxel its first solid cell lies, in cells, from a
    /// point given in cells of that voxel; negative when the way leaves the voxel without
    /// meeting one
    /// </summary>
    private static float CellsAlong(byte[] field, Vector3 from, Vector3 way)
    {
        int x = Math.Clamp((int)MathF.Floor(from.X), 0, SubVoxels.LowMask);
        int y = Math.Clamp((int)MathF.Floor(from.Y), 0, SubVoxels.LowMask);
        int z = Math.Clamp((int)MathF.Floor(from.Z), 0, SubVoxels.LowMask);

        (int stepX, float nextX, float perX) = Crossing(from.X, way.X, x);
        (int stepY, float nextY, float perY) = Crossing(from.Y, way.Y, y);
        (int stepZ, float nextZ, float perZ) = Crossing(from.Z, way.Z, z);

        float at = 0f;

        while (true)
        {
            if (SubVoxels.IsSolid(field, x, y, z)) return at;

            at = MathF.Min(MathF.Min(nextX, nextY), nextZ);

            if (nextX <= nextY && nextX <= nextZ)
            {
                x += stepX;
                nextX += perX;
            }
            else if (nextY <= nextZ)
            {
                y += stepY;
                nextY += perY;
            }
            else
            {
                z += stepZ;
                nextZ += perZ;
            }

            if ((uint)x > SubVoxels.LowMask || (uint)y > SubVoxels.LowMask || (uint)z > SubVoxels.LowMask) return -1f;
        }
    }

    /// <summary>
    /// Along one axis of a grid of unit cells: which way a way steps from cell to cell, how far
    /// along the way its next crossing lies, counted from where the way began, and how far it
    /// is from one crossing to the next
    /// </summary>
    private static (int Step, float Next, float Per) Crossing(float from, float way, int cell)
    {
        if (MathF.Abs(way) < Level) return (0, float.PositiveInfinity, float.PositiveInfinity);

        return way > 0f ? (1, (cell + 1 - from) / way, 1f / way) : (-1, (cell - from) / way, -1f / way);
    }

    private static float Axis(Vector3 vector, int axis) => axis == 0 ? vector.X : axis == 1 ? vector.Y : vector.Z;

    /// <summary>The middle of the grid, which is what <see cref="Position"/> says where it is</summary>
    internal Vector3 GridCentre => _gridCenter;

    /// <summary>
    /// The underside of the body as points to feel with what lies below it, in voxel
    /// coordinates: on every face of a solid voxel that looks the way <paramref name="down"/>
    /// points in the world and has no whole voxel of the body in front of it. A voxel that was
    /// cut has its points where its lowest cells end, not where the whole voxel would. With
    /// <paramref name="fine"/> a face gets four points, near its corners: nothing a voxel wide
    /// slips between them however the body is turned, and a tilted body is felt by the corner
    /// it comes down on. One in the middle is all a very large body can afford.
    /// </summary>
    public List<Vector3> Underside(Vector3 down, bool fine)
    {
        var points = new List<Vector3>();
        Vector3 local = DirectionToLocal(down);

        Span<(int X, int Y, int Z)> ways = stackalloc (int, int, int)[3];
        int count = 0;

        // A face looks down if its normal does at all; one nearly level meets nothing first
        const float atAll = 0.1f;
        if (MathF.Abs(local.X) > atAll) ways[count++] = (MathF.Sign(local.X), 0, 0);
        if (MathF.Abs(local.Y) > atAll) ways[count++] = (0, MathF.Sign(local.Y), 0);
        if (MathF.Abs(local.Z) > atAll) ways[count++] = (0, 0, MathF.Sign(local.Z));

        for (int part = 0; part < _parts.Length; part++)
        {
            byte[]? blocks = _parts[part];
            if (blocks == null && !BlockRegistry.IsSolid(_uniform[part])) continue;

            (int originX, int originY, int originZ) = ChunkOrigin(part);

            for (int way = 0; way < count; way++)
            {
                (int wx, int wy, int wz) = ways[way];

                if (blocks == null)
                {
                    // Solid throughout: only the layer on the side it looks down from can be open
                    for (int a = 0; a < ChunkSize; a++)
                    for (int b = 0; b < ChunkSize; b++)
                    {
                        int x = originX + (wx == 0 ? a : wx > 0 ? ChunkMask : 0);
                        int y = originY + (wy == 0 ? (wx == 0 ? b : a) : wy > 0 ? ChunkMask : 0);
                        int z = originZ + (wz == 0 ? b : wz > 0 ? ChunkMask : 0);

                        AddFacePoints(points, x, y, z, wx, wy, wz, fine);
                    }

                    continue;
                }

                for (int y = 0; y < ChunkSize; y++)
                for (int z = 0; z < ChunkSize; z++)
                for (int x = 0; x < ChunkSize; x++)
                {
                    if (blocks[x + ChunkSize * (z + ChunkSize * y)] == BlockRegistry.Air) continue;

                    AddFacePoints(points, originX + x, originY + y, originZ + z, wx, wy, wz, fine);
                }
            }
        }

        return points;
    }

    /// <summary>The points of one face of a solid voxel, if nothing whole of the body lies in front of it</summary>
    private void AddFacePoints(List<Vector3> points, int x, int y, int z, int wx, int wy, int wz, bool fine)
    {
        (int nx, int ny, int nz) = (x + wx, y + wy, z + wz);
        if (InBounds(nx, ny, nz) && BlockRegistry.IsSolid(BlockAt(nx, ny, nz)) && !_refinements.ContainsKey(Index(nx, ny, nz))) return;

        // The two axes the face spans
        Vector3 u = wx != 0 ? Vector3.UnitY : Vector3.UnitX;
        Vector3 v = wz != 0 ? Vector3.UnitY : Vector3.UnitZ;
        var normal = new Vector3(wx, wy, wz);
        var corner = new Vector3(x, y, z);

        _refinements.TryGetValue(Index(x, y, z), out byte[]? field);

        int quarters = fine ? 2 : 1;
        int span = SubVoxels.Divisions / quarters;

        for (int qu = 0; qu < quarters; qu++)
        for (int qv = 0; qv < quarters; qv++)
        {
            // How far out the voxel reaches under this quarter of the face, in cells: all eight for a whole one
            int reach = SubVoxels.Divisions;

            if (field != null)
            {
                reach = 0;

                for (int cu = qu * span; cu < (qu + 1) * span; cu++)
                for (int cv = qv * span; cv < (qv + 1) * span; cv++)
                for (int depth = SubVoxels.Divisions; depth > reach; depth--)
                {
                    // Cells counted from the back of the voxel towards the face
                    int along = wx + wy + wz > 0 ? depth - 1 : SubVoxels.Divisions - depth;

                    int cx = wx != 0 ? along : cu;
                    int cy = wy != 0 ? along : wx != 0 ? cu : cv;
                    int cz = wz != 0 ? along : cv;

                    if (!SubVoxels.IsSolid(field, cx, cy, cz)) continue;

                    reach = depth;
                    break;
                }

                if (reach == 0) continue;
            }

            // A whole voxel is felt near its corners, which are what a turned body comes down on
            // first; a cut one in the middle of each quarter, where its reach was taken
            float across = fine && field == null ? Corner(qu) : (qu + 0.5f) / quarters;
            float up = fine && field == null ? Corner(qv) : (qv + 0.5f) / quarters;
            float outwards = reach * SubVoxels.CellSize - 0.5f;

            points.Add(corner + new Vector3(0.5f) + normal * outwards + u * (across - 0.5f) + v * (up - 0.5f));
        }

        // The middle of the outermost cell on either side
        static float Corner(int side) => side == 0 ? SubVoxels.CellSize * 0.5f : 1f - SubVoxels.CellSize * 0.5f;
    }
}
