using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// What flies over the city: an airship on its slow round of downtown, a helicopter over the
/// towers and one along the beach, gulls about the end of the pier, and every couple of
/// minutes an airliner climbing out over the sea. Each is a voxel body on a path of its own,
/// so the camera takes them like anything else: a photograph of the airship that is put down
/// in a street leaves an airship in the street.
/// </summary>
internal sealed class Sky
{
    public const int Gulls = 8;

    /// <summary>Something on a path: where it is and which way it flies, for a time in seconds</summary>
    private delegate (Vector3 At, Vector3 Towards) Path(float time);

    private sealed record Flyer(VoxelBody Body, Path Path)
    {
        /// <summary>A rotor of its own, turning over the body, and where it sits: metres ahead of the body's middle and above it</summary>
        public VoxelBody? Rotor { get; init; }
        public Vector2 RotorMount { get; init; }

        /// <summary>How far it rolls from side to side as it flies, in radians, and how many times a second</summary>
        public float Sway { get; init; }
        public float SwayRate { get; init; }
    }

    private const float RotorTurn = 19f;

    private const float AirshipRound = 270f;
    private const float AirshipHeight = 178f;
    private const float HelicopterRound = 200f;
    private const float HelicopterHeight = 165f;

    private readonly List<Flyer> _flyers = new();
    private float _time;

    /// <summary>Everything that flies, for whoever wants to count it or look at it</summary>
    public IEnumerable<VoxelBody> Bodies => _flyers.Select(flyer => flyer.Body);

    public VoxelBody Airship => _flyers[0].Body;

    public Sky(IBodyHost host, CityMaterials materials, Vector3 pierHead, Random random)
    {
        Vector2 downtown = CityTerrain.Downtown;

        // Both go round the middle of downtown, where the towers are tallest, over the lower roofs about it
        Add(host, new Flyer(BuildAirship(materials), Round(downtown, AirshipRound, AirshipRound, AirshipHeight, 9f, 0.4f)));

        Add(host, new Flyer(BuildHelicopter(materials, materials.SignWhite, materials.Awnings[2]), Round(downtown, HelicopterRound, HelicopterRound, HelicopterHeight, -24f, 2.1f))
        {
            Rotor = BuildRotor(materials),
            RotorMount = new Vector2(1.2f, 2.5f),
        });

        // Out along the sand and back over the water, over the pier and short of the harbour's cranes
        int shore = CityTerrain.SouthShore(0);
        Add(host, new Flyer(BuildHelicopter(materials, materials.Awnings[0], materials.SignWhite), Round(new Vector2(0f, shore - 10f), 600f, 55f, 68f, 30f, 0.9f))
        {
            Rotor = BuildRotor(materials),
            RotorMount = new Vector2(1.2f, 2.5f),
        });

        for (int i = 0; i < Gulls; i++)
        {
            float radius = 14f + random.NextSingle() * 34f;
            float height = pierHead.Y - 8f + random.NextSingle() * 22f;
            float speed = (7f + random.NextSingle() * 4f) * (random.Next(2) == 0 ? 1f : -1f);
            Vector2 about = new Vector2(pierHead.X, pierHead.Z) + new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 30f;

            Add(host, new Flyer(BuildGull(materials), Round(about, radius, radius * 0.8f, height, speed, random.NextSingle() * MathF.Tau))
            {
                Sway = 0.25f,
                SwayRate = 0.25f + random.NextSingle() * 0.2f,
            });
        }

        Add(host, new Flyer(BuildAirliner(materials), Climb(new Vector3(-2000f, 110f, 1400f), new Vector3(2000f, 320f, 900f), 78f, 140f)));

        Update(0f);
    }

    private void Add(IBodyHost host, Flyer flyer)
    {
        _flyers.Add(flyer);
        host.AddBody(flyer.Body);
        if (flyer.Rotor != null) host.AddBody(flyer.Rotor);
    }

    public void Update(float dt)
    {
        _time += dt;

        foreach (Flyer flyer in _flyers)
        {
            (Vector3 at, Vector3 towards) = flyer.Path(_time);

            // A body's own forward is its +X
            Quaternion heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-towards.Z, towards.X));
            float roll = flyer.Sway * MathF.Sin(_time * flyer.SwayRate * MathF.Tau + at.Y);

            flyer.Body.Position = at;
            flyer.Body.Orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(towards, roll) * heading);

            if (flyer.Rotor is not { } rotor) continue;

            rotor.Position = at + towards * flyer.RotorMount.X + Vector3.UnitY * flyer.RotorMount.Y;
            rotor.Orientation = heading;
            rotor.Spin = _time * RotorTurn % MathF.Tau;
        }
    }

    /// <summary>Round and round an oval at one height; a negative speed goes the other way</summary>
    private static Path Round(Vector2 about, float alongX, float alongZ, float height, float speed, float phase) => time =>
    {
        float angle = phase + time * speed / MathF.Max(alongX, alongZ);
        var at = new Vector3(about.X + MathF.Cos(angle) * alongX, height, about.Y + MathF.Sin(angle) * alongZ);
        var towards = Vector3.Normalize(new Vector3(-MathF.Sin(angle) * alongX, 0f, MathF.Cos(angle) * alongZ)) * MathF.Sign(speed);

        return (at, towards);
    };

    /// <summary>From one place straight to another, again and again; in between it is nowhere to be seen</summary>
    private static Path Climb(Vector3 from, Vector3 to, float speed, float every) => time =>
    {
        float flown = time % every * speed;
        float whole = Vector3.Distance(from, to);
        Vector3 towards = Vector3.Normalize((to - from) with { Y = 0f });

        // Waiting for its next turn far under the world, where no camera reaches
        return flown <= whole ? (Vector3.Lerp(from, to, flown / whole), towards) : (new Vector3(from.X, -4000f, from.Z), towards);
    };

    /// <summary>An airship: a white hull with the city's name down both sides, four red fins at the tail, a gondola under its belly</summary>
    private static VoxelBody BuildAirship(CityMaterials materials)
    {
        const int size = 2 * VoxelBody.ChunkSize;
        const float halfLong = 28f;
        const float halfThick = 7.5f;
        const string name = "VOXEL";

        var airship = new VoxelBody("airship", size, 1f) { WorldShade = true };
        int nameLong = name.Length * (BlockFont.Width + 1) - 1;

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - (size / 2 + 4);
            float across = z + 0.5f - size / 2;

            float hull = Ellipsoid(along, up, across, halfLong, halfThick, halfThick);
            if (hull <= 1f)
            {
                // A shell: what a photograph cuts open is as hollow as the real thing
                if (Ellipsoid(along, up, across, halfLong - 1.2f, halfThick - 1.2f, halfThick - 1.2f) <= 1f) continue;

                // The name reads from the bow on one side and from the stern on the other, so both read forwards
                int column = (int)MathF.Floor(across > 0f ? along + nameLong * 0.5f : nameLong * 0.5f - along);
                int row = (int)MathF.Floor(3.5f - up);
                bool letter = column >= 0 && column < nameLong && MathF.Abs(across) > 3f &&
                              BlockFont.Dot(name[column / (BlockFont.Width + 1)], column % (BlockFont.Width + 1), row);

                airship.Set(x, y, z, letter || along > halfLong - 5f ? materials.Awnings[2] : materials.SignWhite);
                continue;
            }

            // The fins: upright and level, growing towards the tail
            float fin = (-(halfLong - 11f) - along) / 11f;
            if (fin is > 0f and <= 1f)
            {
                float reach = 3.5f + 6.5f * fin;
                bool upright = MathF.Abs(across) < 0.6f && MathF.Abs(up) < reach;
                bool level = MathF.Abs(up) < 0.6f && MathF.Abs(across) < reach;
                if (upright || level) airship.Set(x, y, z, materials.Awnings[0]);
                continue;
            }

            bool gondola = MathF.Abs(along) < 6f && MathF.Abs(across) < 2f && up < -halfThick + 0.5f && up > -halfThick - 3f;
            if (!gondola) continue;

            bool glass = up > -halfThick - 2f && up < -halfThick - 1f;
            bool lamp = up < -halfThick - 2f && MathF.Abs(along) > 5f;
            airship.Set(x, y, z, lamp ? materials.Lamp : glass ? materials.Window : materials.Steel);
        }

        return airship;
    }

    /// <summary>A helicopter without its rotor: a cabin with a glass nose, a tail boom with a fin, two skids, a lamp under the belly</summary>
    private static VoxelBody BuildHelicopter(CityMaterials materials, byte paint, byte trim)
    {
        const int size = VoxelBody.ChunkSize;
        var helicopter = new VoxelBody("helicopter", size, 0.4f) { WorldShade = true };

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - size / 2;
            float across = z + 0.5f - size / 2;

            if (Ellipsoid(along - 3f, up, across, 7f, 3.4f, 3.2f) <= 1f)
            {
                bool nose = along > 5.5f && up > -1f;
                helicopter.Set(x, y, z, nose ? materials.Window : up < -2f ? trim : paint);
                continue;
            }

            bool boom = along is < -3f and > -14f && MathF.Abs(up - 1.5f) < 0.6f && MathF.Abs(across) < 0.6f;
            bool fin = along is < -12f and > -14.5f && up is > 1f and < 6f && MathF.Abs(across) < 0.6f;
            bool mast = MathF.Abs(along - 3f) < 0.6f && MathF.Abs(across) < 0.6f && up is > 3f and < 6f;
            if (boom || fin || mast)
            {
                helicopter.Set(x, y, z, fin ? trim : paint);
                continue;
            }

            bool skid = MathF.Abs(MathF.Abs(across) - 3f) < 0.6f && MathF.Abs(up + 5.5f) < 0.6f && along is > -4f and < 9f;
            bool strut = MathF.Abs(MathF.Abs(across) - 3f) < 0.6f && up is < -3f and > -5.5f && (MathF.Abs(along) < 0.6f || MathF.Abs(along - 6f) < 0.6f);
            if (skid || strut) helicopter.Set(x, y, z, materials.Steel);

            bool lamp = MathF.Abs(along - 4f) < 0.6f && MathF.Abs(across) < 0.6f && MathF.Abs(up + 3.8f) < 0.6f;
            if (lamp) helicopter.Set(x, y, z, materials.Lamp);
        }

        return helicopter;
    }

    /// <summary>Two blades across each other, lying flat: the rotor turns about its body's own up</summary>
    private static VoxelBody BuildRotor(CityMaterials materials)
    {
        const int size = VoxelBody.ChunkSize;
        var rotor = new VoxelBody("rotor", size, 0.4f) { WorldShade = true };

        for (int i = 1; i < size - 1; i++)
        {
            rotor.Set(i, size / 2, size / 2, materials.Steel);
            rotor.Set(size / 2, size / 2, i, materials.Steel);
        }

        return rotor;
    }

    /// <summary>A gull with its wings out: white, the wings grey with dark tips, a yellow beak</summary>
    private static VoxelBody BuildGull(CityMaterials materials)
    {
        const int size = VoxelBody.ChunkSize;
        var gull = new VoxelBody("gull", size, 0.06f) { WorldShade = true };

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - size / 2;
            float across = z + 0.5f - size / 2;

            if (Ellipsoid(along, up, across, 5.5f, 1.8f, 1.8f) <= 1f || Ellipsoid(along - 5.5f, up - 0.8f, across, 1.8f, 1.6f, 1.6f) <= 1f)
            {
                gull.Set(x, y, z, materials.SignWhite);
                continue;
            }

            if (along is > 7f and < 9f && MathF.Abs(up - 0.6f) < 0.6f && MathF.Abs(across) < 0.6f)
            {
                gull.Set(x, y, z, materials.Awnings[3]);
                continue;
            }

            // The wings: up from the shoulder and down again to the tip, and narrower as they go
            float span = MathF.Abs(across);
            if (span is < 1.5f or > 13f) continue;

            float lift = span < 6f ? span * 0.35f : 2.1f - (span - 6f) * 0.25f;
            float chord = 3f - span * 0.17f;
            bool wing = MathF.Abs(up - lift) < 0.6f && MathF.Abs(along - 0.5f + span * 0.12f) < chord;
            if (wing) gull.Set(x, y, z, span > 10.5f ? materials.Steel : materials.TowerFrame[0]);
        }

        return gull;
    }

    /// <summary>An airliner: a white tube with a row of windows, swept wings with an engine under each, a blue tail, and lamps on the wingtips</summary>
    private static VoxelBody BuildAirliner(CityMaterials materials)
    {
        const int size = 2 * VoxelBody.ChunkSize;
        const float halfLong = 28f;
        var airliner = new VoxelBody("airliner", size, 1f) { WorldShade = true };

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - size / 2;
            float across = z + 0.5f - size / 2;
            if (MathF.Abs(along) > halfLong) continue;

            // The tube, drawn in to the nose and, rising a little, to the tail
            float girth = 2.7f * MathF.Min(1f, MathF.Min((halfLong - along) / 6f + 0.3f, (along + halfLong) / 12f + 0.25f));
            float rise = along < -16f ? (-16f - along) * 0.12f : 0f;
            float fromAxis = MathF.Sqrt((up - rise) * (up - rise) + across * across);
            if (fromAxis <= girth)
            {
                bool window = MathF.Abs(up - 0.5f) < 0.5f && fromAxis > girth - 1f && MathF.Abs(along) < 20f && (x & 1) == 0;
                airliner.Set(x, y, z, window ? materials.Window : materials.SignWhite);
                continue;
            }

            float span = MathF.Abs(across);

            bool wing = span < 26f && MathF.Abs(up + 1.5f) < 0.5f && MathF.Abs(along - (3f - span * 0.45f)) < 5f - span * 0.14f;
            bool tip = wing && span > 25f;
            bool engine = MathF.Abs(span - 9f) < 1.6f && MathF.Abs(up + 3.2f) < 1.3f && along is > -3f and < 4f;
            bool fin = span < 1f && along < -19f && up > 1f && up < 2f + (-19f - along) * 1.1f && up < 11f;
            bool tailplane = span < 9f && MathF.Abs(up - 2.5f) < 0.5f && along < -21f && along > -27f + span * 0.3f;

            if (tip) airliner.Set(x, y, z, materials.Lamp);
            else if (engine) airliner.Set(x, y, z, materials.Steel);
            else if (wing || tailplane) airliner.Set(x, y, z, materials.TowerFrame[0]);
            else if (fin) airliner.Set(x, y, z, materials.Awnings[2]);
        }

        return airliner;
    }

    /// <summary>1 on the surface of an ellipsoid about the origin, less inside it, more outside</summary>
    private static float Ellipsoid(float x, float y, float z, float halfX, float halfY, float halfZ)
        => x * x / (halfX * halfX) + y * y / (halfY * halfY) + z * z / (halfZ * halfZ);
}
