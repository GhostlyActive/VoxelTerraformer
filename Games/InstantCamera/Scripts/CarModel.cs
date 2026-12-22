using VoxelEngine.World;

namespace Games.InstantCamera;

internal enum CarKind : byte
{
    Sedan,
    Taxi,
    Coupe,
    Hatchback,
    Pickup,
    Van,
}

/// <summary>
/// Builds a car as a voxel body of its own: bodywork, glass, lights, four wheels, an engine under
/// the hood and seats inside, at fifteen centimetres a voxel. A car is a body like a photographed
/// piece of terrain, so the camera copies and cuts it like everything else, down to the engine
/// block and the seats a cut through the middle lays open.
///
/// In the grid a car looks along +X with its right side towards +Z, stands with its wheels on
/// <see cref="GroundRow"/> and is centred on the grid's middle in X and Z.
/// </summary>
internal static class CarModel
{
    /// <summary>Metres a voxel of a car measures</summary>
    public const float VoxelSize = 0.15f;

    /// <summary>One sub-chunk, so a car is a single mesh</summary>
    public const int GridSize = VoxelBody.ChunkSize;

    /// <summary>The row of the grid the wheels stand on</summary>
    public const int GroundRow = 10;

    /// <summary>Voxels across a wheel, and how many it is thick</summary>
    public const int WheelDiameter = 5;
    public const int WheelWidth = 2;

    /// <summary>Voxels of tyre and rim in a whole wheel: a disc of five by five without its corners, two thick</summary>
    public const int WheelVoxels = (WheelDiameter * WheelDiameter - 4) * WheelWidth;

    /// <summary>Voxels of engine block under every hood</summary>
    public const int EngineVoxels = EngineLength * EngineRows * (Width - 4);

    private const int Width = 12;
    private const int EngineLength = 6;
    private const int EngineRows = 2;

    /// <summary>
    /// The side view of a kind of car, in voxels from the rear bumper and from the ground:
    /// how long it is, how far the bodywork stands off the ground, where the shoulder line and
    /// the roof are, where the glass house begins and ends and how much its ends lean in, and
    /// where the axles sit.
    /// </summary>
    private readonly record struct Shape(
        int Length, int Clearance, int Shoulder, int Roof,
        int CabinStart, int CabinEnd, int RearRake, int FrontRake,
        int RearAxle, int FrontAxle,
        int Bed = 0, int Cargo = 0);

    private static Shape ShapeOf(CarKind kind) => kind switch
    {
        CarKind.Coupe => new Shape(Length: 29, Clearance: 2, Shoulder: 6, Roof: 9, CabinStart: 8, CabinEnd: 19, RearRake: 3, FrontRake: 3, RearAxle: 5, FrontAxle: 23),
        CarKind.Hatchback => new Shape(Length: 25, Clearance: 2, Shoulder: 6, Roof: 10, CabinStart: 0, CabinEnd: 17, RearRake: 1, FrontRake: 2, RearAxle: 4, FrontAxle: 19),
        CarKind.Pickup => new Shape(Length: 32, Clearance: 3, Shoulder: 7, Roof: 11, CabinStart: 13, CabinEnd: 23, RearRake: 0, FrontRake: 2, RearAxle: 6, FrontAxle: 26, Bed: 12),
        CarKind.Van => new Shape(Length: 31, Clearance: 2, Shoulder: 7, Roof: 13, CabinStart: 0, CabinEnd: 27, RearRake: 0, FrontRake: 3, RearAxle: 6, FrontAxle: 25, Cargo: 17),
        _ => new Shape(Length: 30, Clearance: 2, Shoulder: 6, Roof: 10, CabinStart: 7, CabinEnd: 21, RearRake: 2, FrontRake: 3, RearAxle: 5, FrontAxle: 24),
    };

    /// <summary>Metres from the middle of a car of this kind to its front bumper</summary>
    public static float HalfLength(CarKind kind) => ShapeOf(kind).Length * 0.5f * VoxelSize;

    /// <summary>Metres from the road to the roof of a car of this kind</summary>
    public static float Height(CarKind kind) => ShapeOf(kind).Roof * VoxelSize;

    public static VoxelBody Build(CarKind kind, byte paint, CarMaterials materials)
    {
        Shape shape = ShapeOf(kind);
        var body = new VoxelBody("car", GridSize, VoxelSize) { WorldShade = true };

        int rear = (GridSize - shape.Length) / 2;
        int left = (GridSize - Width) / 2;

        void Put(int x, int row, int z, byte block) => body.Set(rear + x, GroundRow + row, left + z, block);

        FillLowerBody(shape, paint, materials, Put);
        FillCabin(shape, kind, paint, materials, Put);
        FillInside(shape, materials, Put);

        foreach (int axle in stackalloc[] { shape.RearAxle, shape.FrontAxle })
        {
            FillWheel(shape, axle, 0, materials, Put);
            FillWheel(shape, axle, Width - WheelWidth, materials, Put);
        }

        if (kind == CarKind.Taxi)
        {
            int middle = (shape.CabinStart + shape.CabinEnd) / 2;
            for (int z = Width / 2 - 2; z < Width / 2 + 2; z++)
                Put(middle, shape.Roof, z, materials.TaxiSign);
        }

        return body;
    }

    /// <summary>The body below the windows: bodywork with rounded corners, dark bumpers and floor, the lights, and a pickup's open bed</summary>
    private static void FillLowerBody(Shape shape, byte paint, CarMaterials materials, Action<int, int, int, byte> put)
    {
        for (int x = 0; x < shape.Length; x++)
        for (int z = 0; z < Width; z++)
        {
            bool end = x == 0 || x == shape.Length - 1;
            bool side = z == 0 || z == Width - 1;
            if (end && side) continue;

            for (int row = shape.Clearance; row < shape.Shoulder; row++)
            {
                bool floor = row == shape.Clearance;
                put(x, row, z, floor ? materials.Chassis : paint);
            }
        }

        int lightRow = shape.Shoulder - 3;
        foreach (int z in stackalloc[] { 1, 2, Width - 3, Width - 2 })
        for (int row = lightRow; row < lightRow + 2; row++)
        {
            put(shape.Length - 1, row, z, materials.Headlight);
            put(0, row, z, materials.Taillight);
        }

        // The bed: open from above, with the floor and the walls left standing
        for (int x = 1; x < shape.Bed; x++)
        for (int z = 1; z < Width - 1; z++)
        for (int row = shape.Clearance + 2; row < shape.Shoulder; row++)
            put(x, row, z, BlockRegistry.Air);
    }

    /// <summary>
    /// The glass house: glass all round between painted corner posts, under a painted roof. Its
    /// ends lean in towards the roof, and it stands a voxel in from the sides of the body. A van
    /// has sheet metal instead of glass along its cargo space.
    /// </summary>
    private static void FillCabin(Shape shape, CarKind kind, byte paint, CarMaterials materials, Action<int, int, int, byte> put)
    {
        for (int row = shape.Shoulder; row < shape.Roof; row++)
        {
            (int start, int end) = CabinSpan(shape, row);
            (int nextStart, int nextEnd) = CabinSpan(shape, Math.Min(row + 1, shape.Roof - 1));
            bool roof = row == shape.Roof - 1;

            for (int x = start; x < end; x++)
            for (int z = 1; z < Width - 1; z++)
            {
                // The leaning ends are stairs of glass: whatever the row above does not cover is closed
                bool edgeX = x == start || x == end - 1 || x < nextStart || x >= nextEnd;
                bool edgeZ = z == 1 || z == Width - 2;

                if (roof) put(x, row, z, paint);
                else if (edgeX && edgeZ) put(x, row, z, paint);
                else if (edgeX || edgeZ) put(x, row, z, x < shape.Cargo && !edgeX ? paint : materials.Glass);
            }

            // A post between the doors, on cars long enough to have two rows of them
            if (!roof && kind != CarKind.Van && shape.CabinEnd - shape.CabinStart >= 12)
            {
                int post = (shape.CabinStart + shape.CabinEnd) / 2;
                put(post, row, 1, paint);
                put(post, row, Width - 2, paint);
            }
        }
    }

    /// <summary>From where to where the glass house reaches in a row: its ends lean in evenly up to the roof</summary>
    private static (int Start, int End) CabinSpan(Shape shape, int row)
    {
        int steps = Math.Max(1, shape.Roof - 1 - shape.Shoulder);
        int up = row - shape.Shoulder;

        return (shape.CabinStart + (shape.RearRake * up + steps / 2) / steps,
                shape.CabinEnd - (shape.FrontRake * up + steps / 2) / steps);
    }

    /// <summary>What a cut lays open: the hollow of the passenger space with its seats, and the engine block under the hood</summary>
    private static void FillInside(Shape shape, CarMaterials materials, Action<int, int, int, byte> put)
    {
        int cabinStart = Math.Max(shape.CabinStart, shape.Bed) + 1;
        int cabinEnd = shape.CabinEnd - 1;

        for (int x = cabinStart; x < cabinEnd; x++)
        for (int z = 1; z < Width - 1; z++)
        for (int row = shape.Clearance + 1; row < shape.Shoulder; row++)
            put(x, row, z, BlockRegistry.Air);

        // Two seats in front, and a bench behind them where there is room for one
        int seatTop = shape.Shoulder + 2;
        FillSeat(cabinEnd - 6, 2, 5, shape.Clearance + 1, seatTop, materials, put);
        FillSeat(cabinEnd - 6, Width - 5, Width - 2, shape.Clearance + 1, seatTop, materials, put);
        if (cabinEnd - cabinStart >= 11 && shape.Cargo == 0)
            FillSeat(cabinStart + 1, 2, Width - 2, shape.Clearance + 1, seatTop, materials, put);

        int engineStart = shape.Length - 2 - EngineLength;
        for (int x = engineStart; x < engineStart + EngineLength; x++)
        for (int z = 2; z < Width - 2; z++)
        for (int row = shape.Clearance + 1; row < shape.Clearance + 1 + EngineRows; row++)
            put(x, row, z, materials.Engine);
    }

    /// <summary>A seat: a cushion two voxels deep and a back behind it</summary>
    private static void FillSeat(int x, int fromZ, int toZ, int bottom, int top, CarMaterials materials, Action<int, int, int, byte> put)
    {
        for (int z = fromZ; z < toZ; z++)
        {
            for (int row = bottom; row < top; row++) put(x, row, z, materials.Seat);
            for (int row = bottom; row < bottom + 2; row++)
            {
                put(x + 1, row, z, materials.Seat);
                put(x + 2, row, z, materials.Seat);
            }
        }
    }

    /// <summary>
    /// A wheel in its arch: the bodywork makes way a voxel in front of and behind it, and the
    /// disc of tyre with its rim goes in, flush with the side of the car.
    /// </summary>
    private static void FillWheel(Shape shape, int axle, int fromZ, CarMaterials materials, Action<int, int, int, byte> put)
    {
        const int reach = WheelDiameter / 2;
        bool outerFirst = fromZ == 0;

        for (int layer = 0; layer < WheelWidth; layer++)
        {
            int z = fromZ + layer;
            bool outer = outerFirst ? layer == 0 : layer == WheelWidth - 1;

            for (int along = -reach - 1; along <= reach + 1; along++)
            for (int row = shape.Clearance; row < WheelDiameter; row++)
                put(axle + along, row, z, BlockRegistry.Air);

            for (int along = -reach; along <= reach; along++)
            for (int row = 0; row < WheelDiameter; row++)
            {
                bool corner = Math.Abs(along) == reach && (row == 0 || row == WheelDiameter - 1);
                if (corner) continue;

                bool hub = outer && Math.Abs(along) + Math.Abs(row - reach) <= 1;
                put(axle + along, row, z, hub ? materials.Rim : materials.Tire);
            }
        }
    }
}
