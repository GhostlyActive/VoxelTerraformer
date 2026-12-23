namespace Games.InstantCamera;

/// <summary>
/// Letters and digits of five dots by seven, for lettering built out of blocks: the sign on the
/// hill, the numbers on the sound stages and over the freeway. Only the characters the city
/// writes are here.
/// </summary>
internal static class BlockFont
{
    public const int Width = 5;
    public const int Height = 7;

    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
        ['O'] = new[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
        ['S'] = new[] { ".####", "#....", "#....", ".###.", "....#", "....#", "####." },
        ['V'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." },
        ['X'] = new[] { "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#" },
        ['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
        ['P'] = new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
        ['I'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####" },
        ['R'] = new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" },
        ['0'] = new[] { ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###." },
        ['1'] = new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
        ['2'] = new[] { ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####" },
        ['3'] = new[] { "####.", "....#", "....#", ".###.", "....#", "....#", "####." },
        ['4'] = new[] { "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#." },
    };

    /// <summary>Is the dot of a character set? Columns from the left, rows from the top; a space and anything outside are empty.</summary>
    public static bool Dot(char character, int column, int row)
    {
        if ((uint)column >= Width || (uint)row >= Height) return false;
        return Glyphs.TryGetValue(character, out string[]? glyph) && glyph[row][column] == '#';
    }

    public static bool Knows(char character) => character == ' ' || Glyphs.ContainsKey(character);
}
