using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// A wheel found in a car or in a piece of one. <see cref="Centre"/> is in the voxel coordinates
/// of the body. Only a wheel that is still <see cref="Whole"/> rolls; what a cut left of one is
/// a lump of rubber that drags.
/// </summary>
internal readonly record struct Wheel(Vector3 Centre, int Voxels, bool Whole, bool Front);

/// <summary>What a point of a car's surface is, which decides how it rubs on what it touches</summary>
internal enum Touch : byte
{
    /// <summary>Bodywork: it slides</summary>
    Hull,

    /// <summary>Tyre that cannot roll: the rest of a cut wheel</summary>
    Rubber,

    /// <summary>The running surface of a whole wheel: it rolls along the car and grips across it</summary>
    Tread,
}

/// <summary>A point a car touches the world with, in metres from its centre of mass, in the car's own frame</summary>
internal readonly record struct ShellPoint(Vector3 Offset, Touch Touch, bool Front);

/// <summary>Where a wheel that still rolls sits: its hub, in metres from the centre of mass, in the car's own frame</summary>
internal readonly record struct WheelMount(Vector3 Hub, bool Front);

/// <summary>
/// What a car, or whatever a photograph left of one, physically is, read off its voxels alone:
/// how heavy it is and where its weight sits, how hard it is to turn, which wheels are still
/// whole, whether there is an engine in it, and the points of its surface it can touch the world
/// with. A photograph is free to cut a car anywhere; this is what makes the half with the engine
/// and the front wheels drive off dragging its open end, and the other half stay where it is.
/// </summary>
internal sealed class CarAnatomy
{
    /// <summary>Kilograms of a voxel of bodywork; chosen so that a sedan weighs about what a sedan weighs</summary>
    private const float KilogramsPerVoxel = 0.48f;

    /// <summary>A wheel rolls while this share of its voxels is left</summary>
    private const float WheelShare = 0.75f;

    /// <summary>An engine runs while this share of its block is left</summary>
    private const float EngineShare = 0.5f;

    /// <summary>Surface voxels are thinned to one touching point per cube of this many voxels</summary>
    private const int ShellStep = 3;

    /// <summary>Touching points round the running surface of a wheel</summary>
    private const int TreadPoints = 16;

    public int Voxels { get; }
    public float Mass { get; }

    /// <summary>Centre of mass in the body's voxel coordinates</summary>
    public Vector3 CentreOfMass { get; }

    public IReadOnlyList<Wheel> Wheels { get; }
    public int WholeWheels { get; }

    /// <summary>The whole wheels, as the suspension needs them</summary>
    public WheelMount[] Mounts { get; }
    public bool HasEngine { get; }
    public ShellPoint[] Shell { get; }

    /// <summary>Metres from the centre of mass to the furthest touching point</summary>
    public float Radius { get; }

    private readonly Inertia _inverseInertia;

    /// <summary>How a twist applied in the car's own frame turns it: the inverse of its inertia</summary>
    public Vector3 Turn(Vector3 twist) => _inverseInertia.Apply(twist);

    /// <summary>Can it move under its own power? That takes an engine and at least one wheel that still rolls.</summary>
    public bool Drives => HasEngine && WholeWheels > 0;

    private CarAnatomy(int voxels, float mass, Vector3 centreOfMass, Inertia inverseInertia, List<Wheel> wheels, bool hasEngine, ShellPoint[] shell, float scale)
    {
        Voxels = voxels;
        Mass = mass;
        CentreOfMass = centreOfMass;
        _inverseInertia = inverseInertia;
        Wheels = wheels;
        WholeWheels = wheels.Count(wheel => wheel.Whole);
        Mounts = wheels.Where(wheel => wheel.Whole).Select(wheel => new WheelMount((wheel.Centre - centreOfMass) * scale, wheel.Front)).ToArray();
        HasEngine = hasEngine;
        Shell = shell;

        foreach (ShellPoint point in shell)
            Radius = MathF.Max(Radius, point.Offset.Length());
    }

    /// <summary>Reads a body's voxels. Null when nothing is left of it.</summary>
    public static CarAnatomy? Of(VoxelBody body, CarMaterials materials)
    {
        int size = body.Size;
        float scale = body.VoxelScale;
        byte[] blocks = Read(body);

        int At(int x, int y, int z) => x + size * (z + size * y);
        bool Solid(int x, int y, int z)
            => x >= 0 && y >= 0 && z >= 0 && x < size && y < size && z < size && blocks[At(x, y, z)] != BlockRegistry.Air;

        int voxels = 0;
        int engine = 0;
        double weight = 0;
        var moment = new Vector3d();

        for (int y = 0; y < size; y++)
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            byte block = blocks[At(x, y, z)];
            if (block == BlockRegistry.Air) continue;

            double density = materials.Density(block);
            voxels++;
            weight += density;
            moment.Add(x + 0.5, y + 0.5, z + 0.5, density);
            if (block == materials.Engine) engine++;
        }

        if (voxels == 0) return null;

        var centre = new Vector3((float)(moment.X / weight), (float)(moment.Y / weight), (float)(moment.Z / weight));
        float mass = (float)weight * KilogramsPerVoxel;

        Inertia inertia = InertiaOf(blocks, size, scale, centre, materials);
        List<Wheel> wheels = FindWheels(blocks, size, materials);

        var shell = new List<ShellPoint>();
        bool[] rolling = MarkWholeWheels(blocks, size, wheels, materials);

        AddHull(shell, blocks, rolling, size, scale, centre, materials, Solid);
        foreach (Wheel wheel in wheels)
            if (wheel.Whole)
                AddTread(shell, wheel, scale, centre);

        return new CarAnatomy(voxels, mass, centre, inertia.Inverse(), wheels,
            engine >= CarModel.EngineVoxels * EngineShare, shell.ToArray(), scale);
    }

    /// <summary>
    /// The body's blocks in one array. A voxel a photograph cut through counts while at least
    /// half of it is left: less than that is neither weight nor something to stand on.
    /// </summary>
    private static byte[] Read(VoxelBody body)
    {
        int size = body.Size;
        var blocks = new byte[size * size * size];
        bool shaped = body.RefinementCount > 0;

        for (int y = 0; y < size; y++)
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            byte block = (byte)body.Get(x, y, z);
            if (block == BlockRegistry.Air) continue;

            if (shaped && body.TryGetRefinement(x, y, z, out byte[] field))
            {
                int solid = 0;
                foreach (byte cell in field)
                    if (cell >= SubVoxels.Iso) solid++;

                if (solid * 2 < SubVoxels.CellCount) continue;
            }

            blocks[x + size * (z + size * y)] = block;
        }

        return blocks;
    }

    private static Inertia InertiaOf(byte[] blocks, int size, float scale, Vector3 centre, CarMaterials materials)
    {
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;

        // A voxel's own share, as a small cube: it keeps a single voxel or a row of them turnable
        double own = scale * scale / 6.0;

        for (int y = 0; y < size; y++)
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            byte block = blocks[x + size * (z + size * y)];
            if (block == BlockRegistry.Air) continue;

            double m = materials.Density(block) * KilogramsPerVoxel;
            double rx = (x + 0.5 - centre.X) * scale;
            double ry = (y + 0.5 - centre.Y) * scale;
            double rz = (z + 0.5 - centre.Z) * scale;

            xx += m * (ry * ry + rz * rz + own);
            yy += m * (rx * rx + rz * rz + own);
            zz += m * (rx * rx + ry * ry + own);
            xy -= m * rx * ry;
            xz -= m * rx * rz;
            yz -= m * ry * rz;
        }

        return new Inertia(xx, yy, zz, xy, xz, yz);
    }

    /// <summary>Wheels are the connected lumps of tyre and rim</summary>
    private static List<Wheel> FindWheels(byte[] blocks, int size, CarMaterials materials)
    {
        var wheels = new List<Wheel>();
        var seen = new bool[blocks.Length];
        var open = new Stack<int>();

        for (int start = 0; start < blocks.Length; start++)
        {
            if (seen[start] || !materials.IsWheel(blocks[start])) continue;

            int count = 0;
            var sum = Vector3.Zero;
            seen[start] = true;
            open.Push(start);

            while (open.Count > 0)
            {
                int index = open.Pop();
                int x = index % size;
                int z = index / size % size;
                int y = index / (size * size);

                count++;
                sum += new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);

                Visit(x - 1, y, z);
                Visit(x + 1, y, z);
                Visit(x, y - 1, z);
                Visit(x, y + 1, z);
                Visit(x, y, z - 1);
                Visit(x, y, z + 1);
            }

            Vector3 centre = sum / count;
            bool whole = count >= CarModel.WheelVoxels * WheelShare;

            // A whole wheel's centre is known to the voxel: in the middle of its disc and between
            // its two layers. What a cut took off the rim shifts the average, not the wheel.
            if (whole)
                centre = new Vector3(MathF.Floor(centre.X) + 0.5f, MathF.Floor(centre.Y) + 0.5f, MathF.Round(centre.Z));

            wheels.Add(new Wheel(centre, count, whole, centre.X > size * 0.5f));

            void Visit(int x, int y, int z)
            {
                if (x < 0 || y < 0 || z < 0 || x >= size || y >= size || z >= size) return;

                int index = x + size * (z + size * y);
                if (seen[index] || !materials.IsWheel(blocks[index])) return;

                seen[index] = true;
                open.Push(index);
            }
        }

        return wheels;
    }

    /// <summary>The voxels of the wheels that still roll: their running surface stands in for them</summary>
    private static bool[] MarkWholeWheels(byte[] blocks, int size, List<Wheel> wheels, CarMaterials materials)
    {
        var rolling = new bool[blocks.Length];
        float reach = CarModel.WheelDiameter * 0.5f + 0.5f;

        for (int y = 0; y < size; y++)
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            int index = x + size * (z + size * y);
            if (!materials.IsWheel(blocks[index])) continue;

            var voxel = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            foreach (Wheel wheel in wheels)
                if (wheel.Whole && Vector3.DistanceSquared(voxel, wheel.Centre) <= reach * reach)
                    rolling[index] = true;
        }

        return rolling;
    }

    /// <summary>
    /// The points the bodywork can touch the world with: of every small cube of the grid, the
    /// surface voxel furthest from the centre of mass, at the corner of it that faces out. That
    /// keeps every outer corner of whatever shape the cut left, at a few hundred points at most.
    /// </summary>
    private static void AddHull(List<ShellPoint> shell, byte[] blocks, bool[] rolling, int size, float scale, Vector3 centre,
        CarMaterials materials, Func<int, int, int, bool> solid)
    {
        var chosen = new Dictionary<(int, int, int), (Vector3 Point, float Distance, Touch Touch)>();

        for (int y = 0; y < size; y++)
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            int index = x + size * (z + size * y);
            if (blocks[index] == BlockRegistry.Air || rolling[index]) continue;

            float outX = Outward(solid(x - 1, y, z), solid(x + 1, y, z));
            float outY = Outward(solid(x, y - 1, z), solid(x, y + 1, z));
            float outZ = Outward(solid(x, y, z - 1), solid(x, y, z + 1));

            bool surface = !solid(x - 1, y, z) || !solid(x + 1, y, z) || !solid(x, y - 1, z) || !solid(x, y + 1, z) ||
                           !solid(x, y, z - 1) || !solid(x, y, z + 1);
            if (!surface) continue;

            var point = new Vector3(x + 0.5f + outX, y + 0.5f + outY, z + 0.5f + outZ);
            float distance = Vector3.DistanceSquared(point, centre);

            // Cubes counted from the middle of the grid, so the two sides of a car get the same
            // points: a car with more grip on one side pulls to that side
            var cube = (Cube(x, size), Cube(y, size), Cube(z, size));

            if (chosen.TryGetValue(cube, out var best) && best.Distance >= distance) continue;

            Touch touch = materials.IsWheel(blocks[index]) ? Touch.Rubber : Touch.Hull;
            chosen[cube] = (point, distance, touch);
        }

        foreach ((Vector3 point, _, Touch touch) in chosen.Values)
            shell.Add(new ShellPoint((point - centre) * scale, touch, false));
    }

    private static int Cube(int voxel, int size) => (int)MathF.Floor((voxel + 0.5f - size * 0.5f) / ShellStep);

    /// <summary>Half a voxel towards the open side, or the middle where both sides or neither are open</summary>
    private static float Outward(bool solidBelow, bool solidAbove)
        => solidBelow == solidAbove ? 0f : solidBelow ? 0.5f : -0.5f;

    /// <summary>
    /// The running surface of a whole wheel as points on a circle: a wheel of voxels has
    /// corners, and it is the circle that rolls. The circle is the wheel pushed in as far as the
    /// suspension gives: the springs carry the car, and these points are what it lands on when
    /// they are spent, and what meets a kerb head on.
    /// </summary>
    private static void AddTread(List<ShellPoint> shell, Wheel wheel, float scale, Vector3 centre)
    {
        float radius = CarModel.WheelDiameter * 0.5f - CarPhysics.SpringTravel / scale;

        for (int i = 0; i < TreadPoints; i++)
        {
            float angle = i * MathF.Tau / TreadPoints;
            Vector3 point = wheel.Centre + new Vector3(MathF.Cos(angle) * radius, -MathF.Sin(angle) * radius, 0f);
            shell.Add(new ShellPoint((point - centre) * scale, Touch.Tread, wheel.Front));
        }
    }

    private struct Vector3d
    {
        public double X, Y, Z;

        public void Add(double x, double y, double z, double weight)
        {
            X += x * weight;
            Y += y * weight;
            Z += z * weight;
        }
    }
}

/// <summary>A symmetric three by three matrix: the inertia of a body about its centre of mass, or the inverse of it</summary>
internal readonly record struct Inertia(double XX, double YY, double ZZ, double XY, double XZ, double YZ)
{
    public Vector3 Apply(Vector3 v) => new(
        (float)(XX * v.X + XY * v.Y + XZ * v.Z),
        (float)(XY * v.X + YY * v.Y + YZ * v.Z),
        (float)(XZ * v.X + YZ * v.Y + ZZ * v.Z));

    public Inertia Inverse()
    {
        double a = YY * ZZ - YZ * YZ;
        double b = XZ * YZ - XY * ZZ;
        double c = XY * YZ - XZ * YY;
        double determinant = XX * a + XY * b + XZ * c;

        return new Inertia(
            a / determinant,
            (XX * ZZ - XZ * XZ) / determinant,
            (XX * YY - XY * XY) / determinant,
            b / determinant,
            c / determinant,
            (XY * XZ - XX * YZ) / determinant);
    }
}
