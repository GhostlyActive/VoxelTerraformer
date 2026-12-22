using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The big wheel at the end of the pier. It turns, so it cannot be part of the world's grid:
/// the wheel is one voxel body that spins about its axle, and each gondola is a body of its
/// own that goes round with the rim and stays upright under its pivot. Whoever steps into a
/// gondola as it passes over the planks goes round with it. Bodies are what the camera
/// photographs and cuts, so a picture can take a gondola off the wheel, or a third of the
/// wheel from under its gondolas, and the rest turns on.
/// </summary>
internal sealed class FerrisWheel
{
    public const int Gondolas = 12;
    public const float Radius = Pier.WheelRadius;

    /// <summary>Seconds for one turn</summary>
    public const float TurnSeconds = 48f;

    private const int WheelGrid = 2 * VoxelBody.ChunkSize;
    private const float GondolaVoxel = 0.25f;

    /// <summary>A gondola's cabin in its grid: the rows of its floor and its roof, and the first and last voxel of its sides</summary>
    private const int Floor = 8;
    private const int Roof = 18;
    private const int From = 11;
    private const int To = 20;

    /// <summary>
    /// Metres from a gondola's pivot on the rim down to the middle of its body, and on down to
    /// the top of its floor. It hangs low enough for its roof to stay clear of the bar it hangs from.
    /// </summary>
    private const float Hang = 2.5f;
    public const float FloorUnderPivot = Hang + (VoxelBody.ChunkSize / 2 - Floor - 1) * GondolaVoxel;

    /// <summary>Half the cabin from wall to wall, inside</summary>
    private const float InsideHalf = (To - From - 1) * GondolaVoxel * 0.5f;

    private readonly Vector3 _hub;
    private float _turned;

    public VoxelBody Wheel { get; }
    public IReadOnlyList<VoxelBody> Cabins { get; }

    /// <param name="hub">The middle of the wheel; its axle runs north to south</param>
    public FerrisWheel(IBodyHost host, Vector3 hub, CityMaterials materials)
    {
        _hub = hub;

        Wheel = BuildWheel(materials);
        Wheel.Position = hub;

        // The body's own up becomes the axle, level and pointing south
        Wheel.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f);
        host.AddBody(Wheel);

        var cabins = new VoxelBody[Gondolas];
        for (int i = 0; i < Gondolas; i++)
        {
            cabins[i] = BuildGondola(materials, materials.Awnings[i % materials.Awnings.Length]);
            host.AddBody(cabins[i]);
        }

        Cabins = cabins;
        Turn(0f);
    }

    /// <summary>Where on the rim a gondola hangs right now</summary>
    public Vector3 PivotOf(int gondola)
    {
        float angle = gondola * MathF.Tau / Gondolas - _turned;
        return _hub + new Vector3(MathF.Cos(angle), -MathF.Sin(angle), 0f) * Radius;
    }

    /// <summary>The gondola somebody with their feet at a place is standing in, or -1</summary>
    public int CabinOf(Vector3 feet)
    {
        for (int i = 0; i < Gondolas; i++)
        {
            if (Cabins[i].IsEmpty) continue;

            Vector3 from = feet - Cabins[i].Position;
            bool inside = MathF.Abs(from.X) < InsideHalf + 0.2f && MathF.Abs(from.Z) < InsideHalf + 0.2f;

            // From a step under the floor, where it scoops up whoever stands in its way, to just under the roof
            if (inside && from.Y > -(FloorUnderPivot - Hang) - 0.6f && from.Y < (Roof - VoxelBody.ChunkSize / 2) * GondolaVoxel - 0.2f) return i;
        }

        return -1;
    }

    /// <summary>
    /// Turns the wheel on and takes the gondolas round with it, and with them whoever stands
    /// in one: returns where somebody whose feet were at <paramref name="rider"/> is now
    /// </summary>
    public Vector3 Update(float dt, Vector3 rider)
    {
        int cabin = CabinOf(rider);
        if (cabin < 0)
        {
            Turn(dt);
            return rider;
        }

        Vector3 before = Cabins[cabin].Position;
        Turn(dt);

        Vector3 carried = rider + Cabins[cabin].Position - before;
        float floor = Cabins[cabin].Position.Y - (FloorUnderPivot - Hang);
        return carried with { Y = MathF.Max(carried.Y, floor) };
    }

    private void Turn(float dt)
    {
        _turned = (_turned + dt * MathF.Tau / TurnSeconds) % MathF.Tau;
        Wheel.Spin = _turned;

        for (int i = 0; i < Gondolas; i++)
            Cabins[i].Position = PivotOf(i) - Vector3.UnitY * Hang;
    }

    /// <summary>
    /// Two rims far enough apart for the gondolas to hang between them, spokes from the hub
    /// to each, a bar across where every gondola hangs, and lamps round the rims. Built lying
    /// flat in its grid: the grid's up is the axle.
    /// </summary>
    private static VoxelBody BuildWheel(CityMaterials materials)
    {
        var wheel = new VoxelBody("ferris wheel", WheelGrid, 1f) { WorldShade = true };
        const float middle = WheelGrid * 0.5f;
        const int axle = WheelGrid / 2;

        for (int z = 0; z < WheelGrid; z++)
        for (int x = 0; x < WheelGrid; x++)
        {
            float dx = x + 0.5f - middle;
            float dz = z + 0.5f - middle;
            float distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance > Radius + 1f) continue;

            float turn = MathF.Atan2(dz, dx) / MathF.Tau * Gondolas;
            float offSpoke = MathF.Abs(turn - MathF.Round(turn)) * MathF.Tau / Gondolas * distance;

            bool hub = distance < 2.3f;
            bool rim = MathF.Abs(distance - Radius) < 0.75f;
            bool spoke = offSpoke < 0.6f && distance < Radius;

            for (int y = axle - 3; y < axle + 3; y++)
            {
                bool rimLayer = y == axle - 3 || y == axle + 2;

                if (hub) wheel.Set(x, y, z, materials.Awnings[0]);
                else if (rim && rimLayer) wheel.Set(x, y, z, (x + z) % 3 == 0 ? materials.Lamp : materials.SignWhite);
                else if (spoke && rimLayer) wheel.Set(x, y, z, materials.SignWhite);
                else if (rim && offSpoke < 0.6f) wheel.Set(x, y, z, materials.Steel);
            }
        }

        return wheel;
    }

    /// <summary>
    /// A cabin for four: a floor, a rail along both sides with a bench at each, open at both
    /// ends to step in and out, four posts, a roof, and the rod it hangs by
    /// </summary>
    private static VoxelBody BuildGondola(CityMaterials materials, byte paint)
    {
        var gondola = new VoxelBody("gondola", VoxelBody.ChunkSize, GondolaVoxel) { WorldShade = true };
        int pivot = VoxelBody.ChunkSize / 2 + (int)(Hang / GondolaVoxel);

        for (int z = From; z <= To; z++)
        for (int x = From; x <= To; x++)
        {
            bool end = x == From || x == To;
            bool side = z == From || z == To;

            gondola.Set(x, Floor, z, materials.Planks);
            gondola.Set(x, Roof, z, paint);

            // The ends are open between the corners: that is the way in, from the planks the wheel turns over
            bool rail = side || (end && (z < From + 2 || z > To - 2));
            if (rail)
                for (int y = Floor + 1; y <= Floor + 3; y++)
                    gondola.Set(x, y, z, paint);

            if (end && side)
                for (int y = Floor + 4; y < Roof; y++)
                    gondola.Set(x, y, z, materials.SignWhite);

            bool bench = (z == From + 1 || z == To - 1) && !end;
            if (bench) gondola.Set(x, Floor + 1, z, materials.PlanksDark);
        }

        for (int y = Roof + 1; y <= pivot; y++)
        for (int z = 15; z <= 16; z++)
        for (int x = 15; x <= 16; x++)
            gondola.Set(x, y, z, materials.Steel);

        return gondola;
    }
}
