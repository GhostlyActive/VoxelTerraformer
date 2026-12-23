using System.Numerics;

namespace VoxelEngine.World;

/// <summary>
/// A set of voxels of one grid, the world's or a body's, with one bit for each in cubes of 32:
/// a tower of a million blocks takes a few hundred kilobytes, and the air around it nothing. A
/// cube is laid out like a slab of the world and a sub-chunk of a body, x + 32 * (z + 32 * y),
/// and lies where they lie, so a cube of the set is one of theirs.
/// </summary>
public sealed class CellSet
{
    public const int CubeSize = 32;

    private const int Shift = 5;
    private const int Mask = CubeSize - 1;
    private const int Words = CubeSize * CubeSize * CubeSize / 64;

    // A cube's bits, and after them how many are set: an emptied cube is told without counting
    private const int Held = Words;

    private readonly Dictionary<(int X, int Y, int Z), ulong[]> _cubes = new();

    // Voxels are asked for next to one another: nearly every question goes to the cube of the last
    private (int X, int Y, int Z) _lastKey;
    private ulong[]? _last;

    public int Count { get; private set; }

    /// <summary>
    /// The cubes the set has reached into, by their place counted in cubes. One that every voxel
    /// was taken out of again stays among them until <see cref="Trim"/>.
    /// </summary>
    public IReadOnlyCollection<(int X, int Y, int Z)> Cubes => _cubes.Keys;

    /// <summary>False when the voxel was in the set already</summary>
    public bool Add(int x, int y, int z)
    {
        ulong[] cube = CubeOf(x, y, z) ?? NewCube((x >> Shift, y >> Shift, z >> Shift));
        int bit = BitOf(x, y, z);
        ulong flag = 1UL << (bit & 63);

        if ((cube[bit >> 6] & flag) != 0) return false;

        cube[bit >> 6] |= flag;
        cube[Held]++;
        Count++;
        return true;
    }

    /// <summary>False when the voxel was not in the set</summary>
    public bool Remove(int x, int y, int z)
    {
        ulong[]? cube = CubeOf(x, y, z);
        if (cube == null) return false;

        int bit = BitOf(x, y, z);
        ulong flag = 1UL << (bit & 63);

        if ((cube[bit >> 6] & flag) == 0) return false;

        cube[bit >> 6] &= ~flag;
        cube[Held]--;
        Count--;
        return true;
    }

    public bool Contains(int x, int y, int z)
    {
        ulong[]? cube = CubeOf(x, y, z);
        if (cube == null) return false;

        int bit = BitOf(x, y, z);
        return (cube[bit >> 6] & (1UL << (bit & 63))) != 0;
    }

    /// <summary>Takes in every voxel of <paramref name="other"/></summary>
    public void UnionWith(CellSet other)
    {
        foreach (((int X, int Y, int Z) key, ulong[] theirs) in other._cubes)
        {
            if (theirs[Held] == 0) continue;
            if (!_cubes.TryGetValue(key, out ulong[]? mine)) mine = NewCube(key);

            int added = 0;

            for (int word = 0; word < Words; word++)
            {
                added += BitOperations.PopCount(theirs[word] & ~mine[word]);
                mine[word] |= theirs[word];
            }

            mine[Held] += (ulong)added;
            Count += added;
        }
    }

    /// <summary>
    /// Moves every voxel by so many whole cubes: the same voxels, named from a grid whose
    /// corner lies that many cubes further on, as a body's does that was cut out of the world
    /// </summary>
    public void ShiftByCubes(int x, int y, int z)
    {
        if (x == 0 && y == 0 && z == 0) return;

        var moved = new List<KeyValuePair<(int X, int Y, int Z), ulong[]>>(_cubes);
        _cubes.Clear();
        _last = null;

        foreach (((int X, int Y, int Z) key, ulong[] cube) in moved)
            _cubes[(key.X + x, key.Y + y, key.Z + z)] = cube;
    }

    /// <summary>Lets go of the cubes no voxel is left in, so that <see cref="Cubes"/> names only those the set really reaches into</summary>
    public void Trim()
    {
        List<(int X, int Y, int Z)>? empty = null;

        foreach (((int X, int Y, int Z) key, ulong[] cube) in _cubes)
            if (cube[Held] == 0)
                (empty ??= new List<(int X, int Y, int Z)>()).Add(key);

        if (empty == null) return;

        foreach ((int X, int Y, int Z) key in empty) _cubes.Remove(key);
        _last = null;
    }

    /// <summary>Takes every voxel out and lets go of the cubes</summary>
    public void Clear()
    {
        _cubes.Clear();
        _last = null;
        Count = 0;
    }

    /// <summary>Takes every voxel out but holds on to the cubes, for a set that is filled and emptied over and over</summary>
    public void Empty()
    {
        foreach (ulong[] cube in _cubes.Values)
            if (cube[Held] != 0)
                Array.Clear(cube);

        Count = 0;
    }

    /// <summary>Every voxel of the set, cube by cube</summary>
    public void ForEach(Action<int, int, int> visit)
    {
        foreach ((int X, int Y, int Z) key in _cubes.Keys)
            ForEachIn(key, (x, y, z, _) => visit(x, y, z));
    }

    /// <summary>
    /// The voxels of one cube: where each lies in its grid, and where in the cube's own layout,
    /// which is that of a slab and of a sub-chunk
    /// </summary>
    public void ForEachIn((int X, int Y, int Z) cube, Action<int, int, int, int> visit)
    {
        if (!_cubes.TryGetValue(cube, out ulong[]? bits) || bits[Held] == 0) return;

        for (int word = 0; word < Words; word++)
        {
            ulong left = bits[word];

            while (left != 0)
            {
                int at = word * 64 + BitOperations.TrailingZeroCount(left);
                left &= left - 1;

                visit((cube.X << Shift) + (at & Mask), (cube.Y << Shift) + (at >> (2 * Shift)), (cube.Z << Shift) + ((at >> Shift) & Mask), at);
            }
        }
    }

    /// <summary>
    /// Walks through the set one voxel at a time, for a reader that takes a few and comes back
    /// for more. The set has to stay as it is for as long as the walk goes on.
    /// </summary>
    public sealed class Walk
    {
        private readonly CellSet _set;
        private readonly (int X, int Y, int Z)[] _cubes;
        private int _cube = -1;
        private int _word = Words;
        private ulong[]? _bits;
        private ulong _left;

        internal Walk(CellSet set)
        {
            _set = set;
            _cubes = set._cubes.Keys.ToArray();
        }

        /// <summary>The next voxel; false once every one was named</summary>
        public bool Next(out int x, out int y, out int z)
        {
            while (_left == 0)
            {
                if (++_word >= Words)
                {
                    if (++_cube >= _cubes.Length)
                    {
                        (x, y, z) = (0, 0, 0);
                        return false;
                    }

                    _bits = _set._cubes[_cubes[_cube]];
                    _word = 0;
                }

                _left = _bits![_word];
            }

            int at = _word * 64 + BitOperations.TrailingZeroCount(_left);
            _left &= _left - 1;

            (int X, int Y, int Z) cube = _cubes[_cube];
            x = (cube.X << Shift) + (at & Mask);
            y = (cube.Y << Shift) + (at >> (2 * Shift));
            z = (cube.Z << Shift) + ((at >> Shift) & Mask);
            return true;
        }
    }

    public Walk Through() => new(this);

    /// <summary>How many cubes the set spans along the axis it is longest on</summary>
    public int CubesAcross
    {
        get
        {
            var min = (X: int.MaxValue, Y: int.MaxValue, Z: int.MaxValue);
            var max = (X: int.MinValue, Y: int.MinValue, Z: int.MinValue);

            foreach (((int x, int y, int z), ulong[] cube) in _cubes)
            {
                if (cube[Held] == 0) continue;

                min = (Math.Min(min.X, x), Math.Min(min.Y, y), Math.Min(min.Z, z));
                max = (Math.Max(max.X, x), Math.Max(max.Y, y), Math.Max(max.Z, z));
            }

            return min.X > max.X ? 0 : Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)) + 1;
        }
    }

    private static int BitOf(int x, int y, int z) => (x & Mask) + CubeSize * ((z & Mask) + CubeSize * (y & Mask));

    private ulong[]? CubeOf(int x, int y, int z)
    {
        // The shift rounds down for negative coordinates too, as the world's chunks do
        var key = (x >> Shift, y >> Shift, z >> Shift);
        if (_last != null && key == _lastKey) return _last;

        if (!_cubes.TryGetValue(key, out ulong[]? cube)) return null;

        _lastKey = key;
        _last = cube;
        return cube;
    }

    private ulong[] NewCube((int X, int Y, int Z) key)
    {
        var cube = new ulong[Words + 1];

        _cubes[key] = cube;
        _lastKey = key;
        _last = cube;
        return cube;
    }
}
