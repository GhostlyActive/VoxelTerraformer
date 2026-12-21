using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>The sculptures' materials; registered while loading, before the world is generated</summary>
internal readonly record struct GalleryMaterials(byte Plinth, byte Marble, byte Brick, byte Gold, byte Wood, byte Leaves);

/// <summary>
/// The gallery this world grew out of, now a sculpture garden in a park on the boulevard between
/// downtown and the Westside: a ring of plinths, each carrying a shape worth photographing from
/// more than one side.
/// </summary>
internal sealed class SculptureGarden
{
    /// <summary>The garden's reach from its centre; plinths and sculptures stay inside it</summary>
    public const float Radius = 30f;

    private const float RingRadius = 22f;
    private const float PlinthRadius = 3.5f;
    private const int PlinthHeight = 2;

    /// <summary>A shape in a box of world blocks; Sample gets a block centre and returns its material or air</summary>
    private readonly record struct Shape(int MinX, int MinY, int MinZ, int MaxX, int MaxY, int MaxZ, Func<Vector3, byte> Sample);

    private readonly GalleryMaterials _materials;
    private readonly Shape[] _exhibits;

    public Vector2 Centre { get; }

    /// <summary>A garden around <paramref name="centre"/> on ground whose first free row is <paramref name="ground"/></summary>
    public SculptureGarden(GalleryMaterials materials, Vector2 centre, int ground)
    {
        _materials = materials;
        Centre = centre;

        Func<Vector3, byte>[] objects = { Arch, SpiralStair, Sphere, Ring, Tower, BigTree };
        _exhibits = new Shape[objects.Length];

        for (int i = 0; i < objects.Length; i++)
        {
            float angle = (i + 0.5f) * MathF.Tau / objects.Length;
            int x = (int)MathF.Round(centre.X + MathF.Cos(angle) * RingRadius);
            int z = (int)MathF.Round(centre.Y + MathF.Sin(angle) * RingRadius);

            _exhibits[i] = OnPlinth(new Vector3(x + 0.5f, ground + PlinthHeight, z + 0.5f), ground, angle, objects[i]);
        }
    }

    public void Stamp(ChunkCoord coord, byte[] blocks, int worldHeight)
    {
        foreach (Shape exhibit in _exhibits)
            Stamp(exhibit, coord, blocks, worldHeight);
    }

    private static void Stamp(in Shape shape, ChunkCoord coord, byte[] blocks, int worldHeight)
    {
        int originX = coord.X * Chunk.Size;
        int originZ = coord.Z * Chunk.Size;

        int minX = Math.Max(shape.MinX, originX);
        int maxX = Math.Min(shape.MaxX, originX + Chunk.Size - 1);
        int minZ = Math.Max(shape.MinZ, originZ);
        int maxZ = Math.Min(shape.MaxZ, originZ + Chunk.Size - 1);
        int minY = Math.Max(shape.MinY, 0);
        int maxY = Math.Min(shape.MaxY, worldHeight - 1);

        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            byte id = shape.Sample(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
            if (id != BlockRegistry.Air) blocks[Chunk.Index(x - originX, y, z - originZ)] = id;
        }
    }

    /// <summary>
    /// A plinth under <paramref name="top"/> with an object on it. The object sees coordinates
    /// from the centre of the plinth's top, with x running around the ring and z out from the
    /// centre, so its broad side faces the middle of the garden.
    /// </summary>
    private Shape OnPlinth(Vector3 top, int ground, float angle, Func<Vector3, byte> exhibit)
    {
        int x = (int)MathF.Floor(top.X);
        int z = (int)MathF.Floor(top.Z);
        var around = new Vector2(-MathF.Sin(angle), MathF.Cos(angle));
        var outward = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

        return new Shape(x - 5, ground, z - 5, x + 5, ground + PlinthHeight + 17, z + 5, point =>
        {
            Vector3 local = point - top;
            if (local.Y < 0f)
                return local.X * local.X + local.Z * local.Z <= PlinthRadius * PlinthRadius ? _materials.Plinth : BlockRegistry.Air;

            var flat = new Vector2(local.X, local.Z);
            return exhibit(new Vector3(Vector2.Dot(flat, around), local.Y, Vector2.Dot(flat, outward)));
        });
    }

    private byte Arch(Vector3 p)
    {
        if (MathF.Abs(p.Z) > 1f) return BlockRegistry.Air;

        bool leg = p.Y < 4f && MathF.Abs(p.X) is >= 2f and <= 3.2f;
        float bend = MathF.Sqrt(p.X * p.X + (p.Y - 4f) * (p.Y - 4f));
        bool span = p.Y >= 4f && bend is >= 2f and <= 3.2f;

        return leg || span ? _materials.Marble : BlockRegistry.Air;
    }

    private byte SpiralStair(Vector3 p)
    {
        if (p.Y >= 12f) return BlockRegistry.Air;

        float radius = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
        if (radius < 0.8f) return _materials.Brick;
        if (radius > 3.2f) return BlockRegistry.Air;

        // One step per block of height, each a slice of the circle a twelfth further round
        float stepAngle = MathF.Floor(p.Y) * MathF.Tau / 12f;
        float difference = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(p.Z, p.X) - stepAngle, MathF.Tau));
        return difference < MathF.PI / 7f ? _materials.Brick : BlockRegistry.Air;
    }

    private byte Sphere(Vector3 p)
    {
        Vector3 center = new(0f, 3.2f, 0f);
        return Vector3.DistanceSquared(p, center) <= 9f ? _materials.Gold : BlockRegistry.Air;
    }

    private byte Ring(Vector3 p)
    {
        float around = MathF.Sqrt(p.X * p.X + (p.Y - 4f) * (p.Y - 4f)) - 3f;
        return around * around + p.Z * p.Z <= 0.9f * 0.9f ? _materials.Marble : BlockRegistry.Air;
    }

    private byte Tower(Vector3 p)
    {
        if (MathF.Abs(p.X) > 1.5f || MathF.Abs(p.Z) > 1.5f) return BlockRegistry.Air;
        if (p.Y < 14f) return _materials.Brick;
        if (p.Y >= 15f) return BlockRegistry.Air;

        // Battlements: every other block around the edge of the top
        int cornerX = (int)MathF.Floor(p.X);
        int cornerZ = (int)MathF.Floor(p.Z);
        bool edge = MathF.Abs(p.X) > 0.5f || MathF.Abs(p.Z) > 0.5f;
        return edge && ((cornerX + cornerZ) & 1) == 0 ? _materials.Brick : BlockRegistry.Air;
    }

    private byte BigTree(Vector3 p) => Tree(p, trunkHeight: 7, crownRadius: 3.6f);

    private byte Tree(Vector3 p, int trunkHeight, float crownRadius)
    {
        if (MathF.Abs(p.X) < 0.6f && MathF.Abs(p.Z) < 0.6f && p.Y < trunkHeight) return _materials.Wood;

        Vector3 crown = new(0f, trunkHeight + 0.5f, 0f);
        return Vector3.DistanceSquared(p, crown) <= crownRadius * crownRadius ? _materials.Leaves : BlockRegistry.Air;
    }
}
