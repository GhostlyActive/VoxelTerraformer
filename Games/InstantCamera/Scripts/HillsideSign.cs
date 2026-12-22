using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The lettering on the hill above the city: white letters as tall as a house, each on its own
/// footing where the slope has it, so the line of them rises and falls with the ground, and
/// behind every one the scaffold that holds it up. The word is the city's own. A photograph
/// takes the letters one by one, and whoever wants another word puts it together from them.
/// </summary>
internal sealed class HillsideSign : Landmark
{
    public const string Word = "LOS VOXELES";

    /// <summary>Blocks to the dot of a letter: a letter is ten blocks wide and fourteen tall</summary>
    public const int Dot = 2;

    public const int LetterWidth = BlockFont.Width * Dot;
    public const int LetterHeight = BlockFont.Height * Dot;
    public const int Pitch = LetterWidth + 3;

    /// <summary>The west end of the word and the row of blocks its face stands in, looking south over the city</summary>
    public const int West = -628;
    public const int Face = -449;

    private const int Thick = 2;
    private const int ScaffoldReach = 7;

    /// <summary>Metres of slope in front of the letters and behind them that are kept free of trees</summary>
    private const int ClearInFront = 70;
    private const int ClearBehind = 30;

    /// <summary>A letter stands at most this far under the middle of the line: lower ground gets it stilts</summary>
    private const int MostUnder = 3;

    private readonly CityMaterials _materials;
    private readonly int[] _feet;

    public override Box Bounds { get; }

    public HillsideSign(CityMaterials materials)
    {
        _materials = materials;
        _feet = new int[Word.Length];

        // Each letter on the highest ground under it
        for (int letter = 0; letter < Word.Length; letter++)
        {
            int foot = 0;
            for (int x = LetterWest(letter); x < LetterWest(letter) + LetterWidth; x++)
            for (int z = Face - 1; z <= Face; z++)
                foot = Math.Max(foot, CityTerrain.Sample(x, z).Ground);

            _feet[letter] = foot;
        }

        int[] sorted = _feet.OrderBy(foot => foot).ToArray();
        int middle = sorted[sorted.Length / 2];
        for (int letter = 0; letter < _feet.Length; letter++)
            _feet[letter] = Math.Max(_feet[letter], middle - MostUnder);

        int lowest = int.MaxValue;
        for (int x = West; x < West + Word.Length * Pitch; x++)
        for (int z = Face - ScaffoldReach; z <= Face; z++)
            lowest = Math.Min(lowest, CityTerrain.Sample(x, z).Ground);

        Bounds = new Box(West, lowest, Face - Thick + 1 - ScaffoldReach, West + Word.Length * Pitch - 1, _feet.Max() + LetterHeight, Face);
    }

    public static int LetterWest(int letter) => West + letter * Pitch;

    /// <summary>The row the foot of a letter stands in</summary>
    public int FootOf(int letter) => _feet[letter];

    public override bool Covers(int x, int z)
        => x >= Bounds.MinX - 2 && x <= Bounds.MaxX + 2 && z >= Face - ClearBehind && z <= Face + ClearInFront;

    public override byte? BlockAt(int x, int y, int z)
    {
        int letter = (x - West) / Pitch;
        int across = x - LetterWest(letter);
        char character = Word[letter];
        if (character == ' ' || across >= LetterWidth) return null;

        int foot = _feet[letter];
        int up = y - foot;
        int behind = Face - z;

        // The letter itself, two blocks thick
        if (behind < Thick)
        {
            if (up >= 0) return BlockFont.Dot(character, across / Dot, BlockFont.Height - 1 - up / Dot) ? _materials.SignWhite : null;

            // Stilts under its two edges, where the ground falls away under it
            bool stilt = behind == 0 && (across == 0 || across == LetterWidth - 1);
            return stilt && y >= GroundAt(x, z) ? _materials.Steel : null;
        }

        if (y < GroundAt(x, z)) return null;

        // The scaffold right behind it: two posts and a rail every fourth row
        bool post = across == 1 || across == LetterWidth - 2;
        if (behind == Thick)
            return up < LetterHeight - 1 && (post || (up >= 0 && up % 4 == 3)) ? _materials.Steel : null;

        // And from each post a strut back down into the hill
        int back = behind - Thick;
        return post && up == LetterHeight - 2 - 2 * back ? _materials.Steel : null;
    }

    /// <summary>Behind the letters, a little above them, with the scaffold in front and the city beyond</summary>
    public override CityStart? Start
    {
        get
        {
            int x = West + Word.Length * Pitch / 2;
            int z = Face - 26;

            return new CityStart(new Vector3(x + 0.5f, CityTerrain.Sample(x, z).Ground, z + 0.5f), "Behind the letters on the hill")
            {
                LookAt = new Vector3(CityTerrain.Downtown.X - 150f, CityTerrain.CityLevel + 20f, CityTerrain.Downtown.Y),
            };
        }
    }
}
