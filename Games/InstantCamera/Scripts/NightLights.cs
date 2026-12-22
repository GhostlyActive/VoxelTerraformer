using System.Numerics;
using VoxelEngine.Rendering;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The light the lamps give after dark. A lamp is a block like any other, so where the lamps
/// are is read off the world around the player, a slice or two of it each frame: a lamp a
/// photograph took away gives no light, and one a photograph put down gives its light there.
/// The shader has room for a handful of lights, so only the nearest shine on the ground, and
/// each fades as it falls back among them rather than going out with a jump.
/// </summary>
internal sealed class NightLights
{
    /// <summary>Metres around the player that are searched for lamps, and rows below and above their feet</summary>
    public const int Reach = 44;
    private const int Below = 6;
    private const int Above = 22;

    /// <summary>Slices of the search box read in one frame</summary>
    private const int SlicesAFrame = 2;

    /// <summary>Lamps closer together than this count as one: the bank of a floodlight is one light</summary>
    private const int Cluster = 4;

    /// <summary>Lamps that shine on the ground at once, at most</summary>
    public const int Most = 6;

    private const float Range = 20f;

    /// <summary>Brighter than white: most of what a lamp shines on is asphalt</summary>
    private static readonly Vector3 Colour = new(2.4f, 1.95f, 1.2f);

    /// <summary>A floodlight this far beyond its own range is not worth one of the shader's few places</summary>
    private const float FloodlightSlack = 60f;

    private const float HeadlightRange = 22f;
    private static readonly Vector3 HeadlightColour = new(1.1f, 1.05f, 0.9f);

    private readonly VoxelWorld _world;
    private readonly byte _lamp;
    private readonly IReadOnlyList<PointLight> _floodlights;
    private readonly Dictionary<(int X, int Y, int Z), Vector3> _lamps = new();
    private readonly List<(int X, int Y, int Z)> _stale = new();
    private readonly List<(float Distance, Vector3 At)> _nearest = new();
    private int _slice;

    /// <param name="floodlights">Lights that are where they are, whatever the blocks around the player say: a stadium's</param>
    public NightLights(VoxelWorld world, byte lamp, IReadOnlyList<PointLight>? floodlights = null)
    {
        _world = world;
        _lamp = lamp;
        _floodlights = floodlights ?? Array.Empty<PointLight>();
    }

    /// <summary>The lamps known around the player right now</summary>
    public int Known => _lamps.Count;

    /// <summary>
    /// Writes the lights of this frame. <paramref name="glow"/> is how dark it is, 0 to 1: by
    /// day there are none, and nothing is searched. <paramref name="headlights"/> is where the
    /// lights of the car the player drives fall, if they drive one.
    /// </summary>
    public void Update(List<PointLight> lights, Vector3 player, float glow, Vector3? headlights = null)
    {
        lights.Clear();

        if (glow <= 0f)
        {
            _lamps.Clear();
            return;
        }

        for (int i = 0; i < SlicesAFrame; i++) ReadSlice(player);

        if (headlights is { } ahead) lights.Add(new PointLight(ahead, HeadlightRange, HeadlightColour * glow));

        foreach (PointLight flood in _floodlights)
        {
            // Fading in as the player comes near, so it does not take a place from the lamps with a jump
            float beyond = Vector3.Distance(flood.Position, player) - flood.Range;
            if (beyond < FloodlightSlack) lights.Add(flood with { Color = flood.Color * (glow * Math.Clamp(1f - beyond / FloodlightSlack, 0f, 1f)) });
        }

        _nearest.Clear();
        foreach (Vector3 lamp in _lamps.Values) _nearest.Add((Vector3.Distance(lamp, player), lamp));
        _nearest.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        // The first lamp that is left out sets where the last one let in has faded to nothing
        float edge = _nearest.Count > Most ? _nearest[Most].Distance : Reach;

        for (int i = 0; i < Math.Min(Most, _nearest.Count); i++)
            lights.Add(new PointLight(_nearest[i].At, Range, Colour * (glow * Fade(_nearest[i].Distance, edge))));
    }

    /// <summary>How bright a lamp this far away is, when the nearest lamp without a place among the lights is at <paramref name="edge"/></summary>
    public static float Fade(float distance, float edge)
    {
        float t = Math.Clamp((edge - distance) / MathF.Max(edge * 0.3f, 1f), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Reads the whole box around the player at once, instead of over the next frames</summary>
    public void ReadAll(Vector3 player)
    {
        for (int i = 0; i <= 2 * Reach; i++) ReadSlice(player);
    }

    /// <summary>One slice of the box, from north to south and from bottom to top: its lamps are forgotten and read afresh</summary>
    private void ReadSlice(Vector3 player)
    {
        int centreX = (int)MathF.Floor(player.X);
        int centreZ = (int)MathF.Floor(player.Z);
        int feet = (int)MathF.Floor(player.Y);

        _slice = (_slice + 1) % (2 * Reach + 1);
        int x = centreX - Reach + _slice;

        _stale.Clear();
        foreach (((int X, int Y, int Z) key, Vector3 at) in _lamps)
        {
            bool here = (int)MathF.Floor(at.X) == x;
            bool gone = MathF.Abs(at.X - player.X) > Reach + 1 || MathF.Abs(at.Z - player.Z) > Reach + 1;
            if (here || gone) _stale.Add(key);
        }

        foreach ((int X, int Y, int Z) key in _stale) _lamps.Remove(key);

        for (int z = centreZ - Reach; z <= centreZ + Reach; z++)
        for (int y = feet - Below; y <= feet + Above; y++)
        {
            if (_world.GetBlock(x, y, z) != _lamp) continue;

            var key = (CityGrid.FloorDiv(x, Cluster), CityGrid.FloorDiv(y, Cluster), CityGrid.FloorDiv(z, Cluster));
            _lamps.TryAdd(key, new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
        }
    }
}
