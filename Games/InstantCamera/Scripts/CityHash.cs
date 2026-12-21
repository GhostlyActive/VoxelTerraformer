namespace Games.InstantCamera;

/// <summary>
/// Deterministic dice for the city: the same coordinates and salt always roll the same number,
/// on any thread and in any order, which is what lets every chunk build its part of a house or a
/// tower without knowing about the others.
/// </summary>
internal static class CityHash
{
    public static uint Mix(int a, int b, int c = 0, int d = 0)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            h = (h ^ (uint)c) * 16777619u;
            h = (h ^ (uint)d) * 16777619u;

            // Avalanche, so neighbouring inputs land far apart
            h ^= h >> 15;
            h *= 0x2c1b3c6du;
            h ^= h >> 12;
            h *= 0x297a2d39u;
            h ^= h >> 15;
            return h;
        }
    }

    /// <summary>A number in [0, 1) drawn from a seed; each salt is an independent roll</summary>
    public static float Unit(uint seed, int salt) => (Mix((int)seed, salt) & 0xffffff) / 16777216f;

    /// <summary>A whole number in [min, max] drawn from a seed</summary>
    public static int Range(uint seed, int salt, int min, int max) => min + (int)(Unit(seed, salt) * (max - min + 1));

    /// <summary>One of the entries, drawn from a seed</summary>
    public static T Pick<T>(uint seed, int salt, IReadOnlyList<T> options) => options[(int)(Unit(seed, salt) * options.Count)];
}
