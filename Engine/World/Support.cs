using System.Numerics;

namespace VoxelEngine.World;

/// <summary>
/// What a search found loose: blocks of the world and voxels of pieces that hold on to one
/// another and to nothing that stands
/// </summary>
public sealed class LooseGroup
{
    /// <summary>The blocks of the world among them, if any</summary>
    public CellSet? World { get; internal set; }

    /// <summary>The voxels of each piece among them, in the piece's own grid</summary>
    public Dictionary<VoxelBody, CellSet> Pieces { get; } = new();
}

/// <summary>
/// Finds what has lost its hold. The world and the pieces that stand in it are one structure:
/// a block holds on to the blocks around it, by a face, an edge or a corner, and a piece to
/// whatever it touches. What reaches the bottom of the world that way stands. What does not is
/// loose, and comes back as a <see cref="LooseGroup"/>.
///
/// Nobody can walk through a whole city for that, so the search starts where something was
/// cut: from the seeds, and from each of them always on from the lowest block it has reached,
/// since nearly everything stands and the way to the ground leads down. Only what really hangs
/// free is walked through to its last block, and past <c>mostBlocks</c> of them it is left
/// standing: too much to fall. Where the world is not loaded nothing is known, and what leads
/// there stands too.
///
/// The work is done in steps, a number of blocks at a time, so that the fall of a tower does
/// not stop the frame it was cut in.
/// </summary>
public sealed class Support
{
    private const int World = 0;

    private const int ChunkShift = 5;
    private const int ChunkMask = Chunk.Size - 1;

    private enum Find { Empty, Solid, Unknown }

    private readonly record struct Node(int Grid, int X, int Y, int Z);

    /// <summary>Places to start from, in one grid</summary>
    private readonly record struct Seeds(int Grid, CellSet Places);

    /// <summary>A neighbour across an edge or a corner, and the face neighbours it can also be reached through, as bits</summary>
    private readonly record struct Diagonal(int X, int Y, int Z, int Between);

    private static readonly (int X, int Y, int Z)[] Faces = { (0, 1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, -1, 0) };
    private static readonly Diagonal[] Diagonals = BuildDiagonals();

    private readonly VoxelWorld _world;
    private readonly VoxelBody[] _pieces;
    private readonly Dictionary<VoxelBody, int> _gridOf = new();
    private readonly int _most;

    // Per grid, the world first and then the pieces: what is known to stand, what an earlier
    // search found loose, and what the search that is running has reached
    private readonly CellSet[] _held;
    private readonly CellSet[] _gone;
    private readonly CellSet[] _current;
    private readonly List<int> _touched = new();

    // Where each piece's voxels can be in the world, and all of them together
    private readonly (Vector3 Min, Vector3 Max)[] _reach;
    private readonly (Vector3 Min, Vector3 Max) _reachOfAll;

    // The seeds are walked through as they come and never copied: a deep cut leaves hundreds
    // of thousands, and a list of them would be made in the one frame that can least afford it
    private readonly List<Seeds> _seeds = new();
    private CellSet? _named;
    private CellSet.Walk? _walk;
    private int _walked;
    private Node _seed;
    private bool _haveSeed;

    private readonly List<LooseGroup> _loose = new();

    // What the running search has reached and not looked at yet, by the row it is in: the
    // lowest goes first. Under a ledge that takes the search along the ledge to where it ends
    // and down from there, rather than through all that stands on it.
    private readonly List<Node>[] _open;
    private int _lowest;
    private int _highest = -1;
    private int _waiting;

    // Most searches are over after a few blocks, down to the ground or to something known to
    // stand. Those are settled block by block; going through whole cubes of bits for each of
    // them is what a cut a kilometre long, with its hundreds of thousands of seeds, cannot afford.
    private const int Few = 512;
    private readonly List<Node> _first = new(Few);
    private int _around = -1;
    private int _reached;
    private bool _searching;

    /// <summary>Blocks looked at so far, for whoever wants to know what a search cost</summary>
    public long Looked { get; private set; }

    // The chunk asked last: neighbours are in the same one as a rule
    private Chunk? _chunk;
    private int _chunkX = int.MinValue;
    private int _chunkZ = int.MinValue;

    private readonly bool[] _faceHolds = new bool[6];

    /// <summary>
    /// A search in <paramref name="world"/> and among <paramref name="pieces"/>, the bodies that
    /// stand in it and can hold or be held. A loose group of more than <paramref name="mostBlocks"/>
    /// is left standing.
    /// </summary>
    public Support(VoxelWorld world, IReadOnlyList<VoxelBody> pieces, int mostBlocks)
    {
        _world = world;
        _pieces = pieces.ToArray();
        _most = mostBlocks;

        int grids = _pieces.Length + 1;
        _held = new CellSet[grids];
        _gone = new CellSet[grids];
        _current = new CellSet[grids];

        for (int grid = 0; grid < grids; grid++)
        {
            _held[grid] = new CellSet();
            _gone[grid] = new CellSet();
            _current[grid] = new CellSet();
        }

        _open = new List<Node>[world.Height];
        for (int row = 0; row < _open.Length; row++) _open[row] = new List<Node>();
        _lowest = _open.Length - 1;

        _reach = new (Vector3, Vector3)[_pieces.Length];
        var all = (Min: new Vector3(float.MaxValue), Max: new Vector3(float.MinValue));

        for (int i = 0; i < _pieces.Length; i++)
        {
            _gridOf[_pieces[i]] = i + 1;
            _reach[i] = _pieces[i].WorldReach();
            all = (Vector3.Min(all.Min, _reach[i].Min), Vector3.Max(all.Max, _reach[i].Max));
        }

        _reachOfAll = all;
    }

    /// <summary>What was found loose so far</summary>
    public IReadOnlyList<LooseGroup> Loose => _loose;

    /// <summary>
    /// Start from a place in the world where something was cut: from the block there if one is
    /// left, and from the blocks around it if not
    /// </summary>
    public void SeedWorld(int x, int y, int z)
    {
        if (_named == null) _seeds.Add(new Seeds(World, _named = new CellSet()));

        _named.Add(x, y, z);
    }

    /// <summary>
    /// Start from places in the world where something was cut. The set is read as the search
    /// goes, not copied: it has to stay as it is until the search is through.
    /// </summary>
    public void SeedWorld(CellSet places) => _seeds.Add(new Seeds(World, places));

    /// <summary>
    /// Start from voxels of a piece; one the search does not know is passed over. The set is
    /// read as the search goes, like the world's, and a voxel that is no longer there is
    /// started from by what is around it, like a place in the world.
    /// </summary>
    public void SeedPiece(VoxelBody piece, CellSet voxels)
    {
        if (_gridOf.TryGetValue(piece, out int grid)) _seeds.Add(new Seeds(grid, voxels));
    }

    /// <summary>
    /// Goes on with the search for up to <paramref name="blocks"/> blocks. True once every seed
    /// is settled: then <see cref="Loose"/> holds all there is.
    /// </summary>
    public bool Step(int blocks)
    {
        for (; blocks > 0; blocks--)
        {
            if (_searching)
            {
                while (_open[_lowest].Count == 0) _lowest++;

                List<Node> row = _open[_lowest];
                Node node = row[^1];
                row.RemoveAt(row.Count - 1);
                _waiting--;

                Looked++;

                if (++_reached > _most || Expand(node)) Settle(stands: true);
                else if (_waiting == 0) Settle(stands: false);
            }
            else if (NextSeed()) StartFromSeed();
            else return true;
        }

        return !_searching && !NextSeed();
    }

    /// <summary>Is there a seed to start from? The next one is taken up if none is in hand.</summary>
    private bool NextSeed()
    {
        while (!_haveSeed)
        {
            if (_walk == null)
            {
                if (_walked >= _seeds.Count) return false;

                // Places named one by one after this go into a set of their own, which is walked later
                if (ReferenceEquals(_seeds[_walked].Places, _named)) _named = null;

                _walk = _seeds[_walked].Places.Through();
            }

            if (_walk.Next(out int x, out int y, out int z))
            {
                _seed = new Node(_seeds[_walked].Grid, x, y, z);
                _haveSeed = true;
            }
            else
            {
                _walk = null;
                _walked++;
            }
        }

        return true;
    }

    /// <summary>One more place to start from: the seed in hand, or the next of the blocks around it if a cut emptied it</summary>
    private void StartFromSeed()
    {
        Node seed = _seed;

        if (_around < 0)
        {
            if (Look(seed.Grid, seed.X, seed.Y, seed.Z, out _) == Find.Empty)
            {
                _around = 0;
                return;
            }

            _haveSeed = false;
            Start(seed.Grid, seed.X, seed.Y, seed.Z);
            return;
        }

        (int dx, int dy, int dz) = (_around % 3 - 1, _around / 3 % 3 - 1, _around / 9 - 1);

        if (++_around == 27)
        {
            _around = -1;
            _haveSeed = false;
        }

        Start(seed.Grid, seed.X + dx, seed.Y + dy, seed.Z + dz);
    }

    private void Start(int grid, int x, int y, int z)
    {
        if (Look(grid, x, y, z, out byte[]? shape) != Find.Solid) return;
        if (_held[grid].Contains(x, y, z) || _gone[grid].Contains(x, y, z)) return;

        // Face on face with a whole voxel that stands: it stands too, and that takes no search
        // to say. Along a cut through the ground nearly every seed is such a one.
        if (shape == null)
        {
            foreach ((int dx, int dy, int dz) in Faces)
            {
                if (!_held[grid].Contains(x + dx, y + dy, z + dz)) continue;
                if (Look(grid, x + dx, y + dy, z + dz, out byte[]? theirs) != Find.Solid || theirs != null) continue;

                _held[grid].Add(x, y, z);
                return;
            }
        }

        _searching = true;
        _reached = 0;
        Reach(grid, x, y, z);
    }

    /// <summary>The running search is over: what it reached stands, or is a loose group of its own</summary>
    private void Settle(bool stands)
    {
        // What cannot be one body cannot fall as one either
        if (!stands && _current[World].CubesAcross * CellSet.CubeSize > VoxelBody.MaxSize) stands = true;

        LooseGroup? group = stands ? null : new LooseGroup();

        if (stands && _first.Count < Few)
        {
            foreach (Node node in _first)
            {
                _held[node.Grid].Add(node.X, node.Y, node.Z);
                _current[node.Grid].Remove(node.X, node.Y, node.Z);
            }

            _touched.Clear();
        }

        foreach (int grid in _touched)
        {
            CellSet reached = _current[grid];

            if (stands)
            {
                _held[grid].UnionWith(reached);
                reached.Empty();
                continue;
            }

            // Searches that were settled block by block left their cubes behind, empty
            reached.Trim();

            _gone[grid].UnionWith(reached);
            _current[grid] = new CellSet();

            if (grid == World) group!.World = reached;
            else group!.Pieces[_pieces[grid - 1]] = reached;
        }

        if (group != null) _loose.Add(group);

        for (int row = _lowest; row <= _highest; row++) _open[row].Clear();

        _lowest = _open.Length - 1;
        _highest = -1;
        _waiting = 0;
        _first.Clear();
        _touched.Clear();
        _searching = false;
    }

    /// <summary>
    /// Takes a voxel into the running search, unless it has it already or the voxel went with a
    /// loose group before. True when the voxel is known to stand: then so does the search.
    /// </summary>
    private bool Reach(int grid, int x, int y, int z)
    {
        if (_held[grid].Contains(x, y, z)) return true;
        if (_gone[grid].Contains(x, y, z)) return false;

        CellSet current = _current[grid];
        if (!current.Add(x, y, z)) return false;

        if (!_touched.Contains(grid)) _touched.Add(grid);
        if (_first.Count < Few) _first.Add(new Node(grid, x, y, z));

        int row = Math.Clamp(grid == World ? y : (int)_pieces[grid - 1].ToWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f)).Y, 0, _open.Length - 1);

        _open[row].Add(new Node(grid, x, y, z));
        _lowest = Math.Min(_lowest, row);
        _highest = Math.Max(_highest, row);
        _waiting++;
        return false;
    }

    /// <summary>Looks at everything a voxel holds on to. True when any of it stands.</summary>
    private bool Expand(Node node)
    {
        (int grid, int x, int y, int z) = node;

        // The bottom of the world is what everything stands on
        if (grid == World && y <= 0) return true;

        Look(grid, x, y, z, out byte[]? shape);

        // Face neighbours that are whole blocks: what lies across an edge or a corner beyond
        // one of them is reached through it, and need not be looked at from here
        int whole = 0;

        for (int face = 0; face < 6; face++)
        {
            (int dx, int dy, int dz) = Faces[face];
            Find found = Look(grid, x + dx, y + dy, z + dz, out byte[]? theirs);
            if (found == Find.Unknown) return true;

            bool holds = found == Find.Solid && ((shape == null && theirs == null) || Touching(shape, theirs, dx, dy, dz));

            _faceHolds[face] = holds;

            if (!holds) continue;
            if (_held[grid].Contains(x + dx, y + dy, z + dz)) return true;
            if (shape == null && theirs == null) whole |= 1 << face;
        }

        foreach (Diagonal diagonal in Diagonals)
        {
            if ((whole & diagonal.Between) != 0) continue;

            (int nx, int ny, int nz) = (x + diagonal.X, y + diagonal.Y, z + diagonal.Z);
            Find found = Look(grid, nx, ny, nz, out byte[]? theirs);
            if (found == Find.Unknown) return true;
            if (found == Find.Empty) continue;
            if ((shape != null || theirs != null) && !Touching(shape, theirs, diagonal.X, diagonal.Y, diagonal.Z)) continue;

            if (Reach(grid, nx, ny, nz)) return true;
        }

        for (int face = 0; face < 6; face++)
        {
            if (!_faceHolds[face]) continue;

            (int dx, int dy, int dz) = Faces[face];
            if (Reach(grid, x + dx, y + dy, z + dz)) return true;
        }

        return grid == World ? WorldTouchesStanding(x, y, z) : PieceTouchesStanding(grid, x, y, z);
    }

    /// <summary>
    /// What pieces a block of the world touches: any that is solid where the block is, or in
    /// the room next to one of its faces. Where a block it holds on to is next to it there is no
    /// such room to ask about: that block is looked at itself, and asks for its own place.
    /// </summary>
    private bool WorldTouchesStanding(int x, int y, int z)
    {
        if (_pieces.Length == 0) return false;

        var centre = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
        if (!Within(_reachOfAll, centre, 1.5f)) return false;

        if (TouchesPiece(centre, except: -1)) return true;

        for (int face = 0; face < 6; face++)
        {
            if (_faceHolds[face]) continue;

            (int dx, int dy, int dz) = Faces[face];
            if (TouchesPiece(centre + new Vector3(dx, dy, dz), except: -1)) return true;
        }

        return false;
    }

    /// <summary>
    /// What a voxel of a piece touches, in the world and in the other pieces: whatever is solid
    /// where the voxel is, or in the room next to one of its faces
    /// </summary>
    private bool PieceTouchesStanding(int grid, int x, int y, int z)
    {
        VoxelBody piece = _pieces[grid - 1];
        var local = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);

        if (TouchesAt(piece.ToWorld(local), grid - 1)) return true;

        for (int face = 0; face < 6; face++)
        {
            if (_faceHolds[face]) continue;

            (int dx, int dy, int dz) = Faces[face];
            if (TouchesAt(piece.ToWorld(local + new Vector3(dx, dy, dz)), grid - 1)) return true;
        }

        return false;
    }

    /// <summary>Takes in what is solid at a point, in the world and in every piece but one. True when any of it stands.</summary>
    private bool TouchesAt(Vector3 point, int except)
    {
        int x = (int)MathF.Floor(point.X);
        int y = (int)MathF.Floor(point.Y);
        int z = (int)MathF.Floor(point.Z);

        Find found = Look(World, x, y, z, out byte[]? shape);
        if (found == Find.Unknown) return true;

        if (found == Find.Solid && (shape == null || SolidCellAt(shape, point.X - x, point.Y - y, point.Z - z)) && Reach(World, x, y, z))
            return true;

        return TouchesPiece(point, except);
    }

    private bool TouchesPiece(Vector3 point, int except)
    {
        for (int i = 0; i < _pieces.Length; i++)
        {
            if (i == except || !Within(_reach[i], point, 0f)) continue;

            Vector3 local = _pieces[i].ToLocal(point);
            int x = (int)MathF.Floor(local.X);
            int y = (int)MathF.Floor(local.Y);
            int z = (int)MathF.Floor(local.Z);

            if (Look(i + 1, x, y, z, out byte[]? shape) != Find.Solid) continue;
            if (shape != null && !SolidCellAt(shape, local.X - x, local.Y - y, local.Z - z)) continue;

            if (Reach(i + 1, x, y, z)) return true;
        }

        return false;
    }

    private static bool Within((Vector3 Min, Vector3 Max) box, Vector3 point, float margin)
        => point.X >= box.Min.X - margin && point.X <= box.Max.X + margin &&
           point.Y >= box.Min.Y - margin && point.Y <= box.Max.Y + margin &&
           point.Z >= box.Min.Z - margin && point.Z <= box.Max.Z + margin;

    private static bool SolidCellAt(byte[] shape, float x, float y, float z)
        => SubVoxels.IsSolid(shape,
            Math.Min((int)(x * SubVoxels.Divisions), SubVoxels.LowMask),
            Math.Min((int)(y * SubVoxels.Divisions), SubVoxels.LowMask),
            Math.Min((int)(z * SubVoxels.Divisions), SubVoxels.LowMask));

    /// <summary>
    /// What a grid holds at a voxel, with the voxel's shape if it has one. A shaped voxel
    /// without a single solid cell, the sliver a cut can leave, holds nothing and is not there.
    /// </summary>
    private Find Look(int grid, int x, int y, int z, out byte[]? shape)
    {
        shape = null;

        if (grid != World)
        {
            VoxelBody piece = _pieces[grid - 1];
            if (!BlockRegistry.IsSolid(piece.Get(x, y, z))) return Find.Empty;

            if (piece.RefinementCount > 0 && piece.TryGetRefinement(x, y, z, out byte[] cut))
            {
                if (!HasSolidCell(cut)) return Find.Empty;
                shape = cut;
            }

            return Find.Solid;
        }

        if (y < 0 || y >= _world.Height) return Find.Empty;

        int chunkX = x >> ChunkShift;
        int chunkZ = z >> ChunkShift;

        if (chunkX != _chunkX || chunkZ != _chunkZ)
        {
            _chunkX = chunkX;
            _chunkZ = chunkZ;
            _chunk = _world.TryGetChunk(new ChunkCoord(chunkX, chunkZ), out Chunk loaded) ? loaded : null;
        }

        if (_chunk == null) return Find.Unknown;

        (int localX, int localZ) = (x & ChunkMask, z & ChunkMask);
        if (!BlockRegistry.IsSolid(_chunk.GetLocal(localX, y, localZ, _world.Height))) return Find.Empty;

        if (_chunk.RefinementCount > 0 && _chunk.TryGetRefinement(localX, y, localZ, _world.Height, out byte[] field))
        {
            if (!HasSolidCell(field)) return Find.Empty;
            shape = field;
        }

        return Find.Solid;
    }

    private static bool HasSolidCell(byte[] field) => field.AsSpan().IndexOfAnyInRange(SubVoxels.Iso, byte.MaxValue) >= 0;

    /// <summary>
    /// Do two voxels next to each other really touch? Whole ones always do. A shaped one only
    /// where solid cells of both meet across the face, the edge or the corner between them: a cut
    /// that left half a block on either side of a gap did part them.
    /// </summary>
    private static bool Touching(byte[]? mine, byte[]? theirs, int dx, int dy, int dz)
    {
        const int last = SubVoxels.LowMask;

        for (int a = 0; a <= (dx == 0 ? last : 0); a++)
        for (int b = 0; b <= (dy == 0 ? last : 0); b++)
        for (int c = 0; c <= (dz == 0 ? last : 0); c++)
        {
            bool here = mine == null || SubVoxels.IsSolid(mine, Side(dx, a, last), Side(dy, b, last), Side(dz, c, last));
            if (!here) continue;

            if (theirs == null || SubVoxels.IsSolid(theirs, Side(-dx, a, last), Side(-dy, b, last), Side(-dz, c, last))) return true;
        }

        return false;

        // The cell layer towards the other voxel, or along the shared face any cell of it
        static int Side(int towards, int along, int last) => towards == 0 ? along : towards > 0 ? last : 0;
    }

    private static Diagonal[] BuildDiagonals()
    {
        var diagonals = new List<Diagonal>();

        for (int dy = 1; dy >= -1; dy--)
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) < 2) continue;

            int between = 0;
            for (int face = 0; face < 6; face++)
            {
                (int fx, int fy, int fz) = Faces[face];
                if ((fx != 0 && fx == dx) || (fy != 0 && fy == dy) || (fz != 0 && fz == dz)) between |= 1 << face;
            }

            diagonals.Add(new Diagonal(dx, dy, dz, between));
        }

        return diagonals.ToArray();
    }
}
