using Raylib_cs;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// What the cars are made of. The materials are more than paint: a piece of a car drives or does
/// not by the tyres and the engine that are left in it, and how heavy it is and where its weight
/// sits comes from what each voxel is.
/// </summary>
internal sealed class CarMaterials
{
    public required byte Tire { get; init; }
    public required byte Rim { get; init; }
    public required byte Glass { get; init; }
    public required byte Chassis { get; init; }
    public required byte Engine { get; init; }
    public required byte Seat { get; init; }
    public required byte Headlight { get; init; }
    public required byte Taillight { get; init; }
    public required byte TaxiSign { get; init; }

    /// <summary>The colours a car comes in; the last one is the taxi's</summary>
    public required byte[] Paints { get; init; }

    public byte TaxiPaint => Paints[^1];

    public static CarMaterials Register() => new()
    {
        Tire = Block("car.tire", 30, 30, 32),
        Rim = Block("car.rim", 186, 190, 196),
        Glass = Block("car.glass", 44, 58, 74),
        Chassis = Block("car.chassis", 54, 56, 60),
        Engine = Block("car.engine", 104, 108, 116),
        Seat = Block("car.seat", 92, 74, 60),
        Headlight = BlockRegistry.Register("car.headlight", new Color(252, 246, 214, 255), emissive: 0.6f),
        Taillight = BlockRegistry.Register("car.taillight", new Color(206, 34, 30, 255), emissive: 0.35f),
        TaxiSign = Block("car.taxisign", 246, 244, 236),

        Paints = new[]
        {
            Block("car.paint.white", 236, 236, 232),
            Block("car.paint.silver", 170, 174, 180),
            Block("car.paint.black", 40, 42, 46),
            Block("car.paint.red", 186, 40, 36),
            Block("car.paint.blue", 44, 82, 152),
            Block("car.paint.green", 52, 110, 84),
            Block("car.paint.orange", 222, 122, 44),
            Block("car.paint.teal", 70, 150, 160),
            Block("car.paint.taxi", 240, 190, 40),
        },
    };

    /// <summary>Tyre or the rim inside it: what a wheel is made of</summary>
    public bool IsWheel(int block) => block == Tire || block == Rim;

    /// <summary>
    /// Weight of a voxel relative to sheet metal. A car is heavy low down and in front: the
    /// engine and the floor weigh several times what the same volume of bodywork does, and the
    /// glass house on top next to nothing. That is what keeps a car on its wheels in a bend and
    /// lets the front half of one stand on its own.
    /// </summary>
    public float Density(int block)
    {
        if (block == Engine) return 6f;
        if (block == Chassis) return 3.5f;
        if (block == Glass) return 0.4f;
        if (block == Seat) return 0.6f;
        if (block == Tire || block == Rim) return 1.2f;
        return 1f;
    }

    /// <summary>
    /// How far a knock reaches into a voxel of this, relative to sheet metal; never more than
    /// glass, which goes at a touch. The tyres, the floor and above all the engine block take
    /// a good deal more than the bodywork around them, so a car is dented long before it is stopped.
    /// </summary>
    public float Brittleness(int block)
    {
        if (block == Glass) return 1.7f;
        if (block == Headlight || block == Taillight) return 1.3f;
        if (block == Tire || block == Rim) return 0.8f;
        if (block == Chassis) return 0.7f;
        if (block == Engine) return 0.55f;
        return 1f;
    }

    private static byte Block(string name, byte red, byte green, byte blue)
        => BlockRegistry.Register(name, new Color(red, green, blue, (byte)255));
}
