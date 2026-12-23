using Raylib_cs;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The city's materials. Registered while loading, before the first chunk is generated; the
/// registry hands out the same ids on every later start, since names and colours stay the same.
/// </summary>
internal sealed class CityMaterials
{
    public required byte Asphalt { get; init; }
    public required byte RoadPaint { get; init; }
    public required byte CentreLine { get; init; }
    public required byte Sidewalk { get; init; }
    public required byte Concrete { get; init; }
    public required byte Lawn { get; init; }
    public required byte Soil { get; init; }
    public required byte Sand { get; init; }
    public required byte Sea { get; init; }
    public required byte Pool { get; init; }

    public required byte Window { get; init; }
    public required byte Door { get; init; }
    public required byte Roof { get; init; }
    public required byte Tiles { get; init; }
    public required byte Machinery { get; init; }
    public required byte Helipad { get; init; }

    /// <summary>House walls, from white to the pastels of a beach town</summary>
    public required byte[] Stucco { get; init; }

    /// <summary>Walls of shops and low offices</summary>
    public required byte[] ShopWalls { get; init; }

    public required byte[] Awnings { get; init; }

    public required byte[] TowerGlass { get; init; }
    public required byte[] TowerFrame { get; init; }
    public required byte[] TowerStone { get; init; }

    public required byte PalmTrunk { get; init; }
    public required byte PalmLeaves { get; init; }
    public required byte Bark { get; init; }
    public required byte[] Leaves { get; init; }
    public required byte Needles { get; init; }
    public required byte Shrub { get; init; }

    /// <summary>The white of the letters on the hill</summary>
    public required byte SignWhite { get; init; }

    /// <summary>The green of a freeway sign</summary>
    public required byte SignGreen { get; init; }

    /// <summary>Dark steel: scaffolds, masts, the legs of a water tower</summary>
    public required byte Steel { get; init; }

    /// <summary>The weathered copper of the observatory's domes</summary>
    public required byte Copper { get; init; }

    /// <summary>The planks of the pier, and the darker wood of its piles and rails</summary>
    public required byte Planks { get; init; }
    public required byte PlanksDark { get; init; }

    /// <summary>The glass of a lamp</summary>
    public required byte Lamp { get; init; }

    /// <summary>Iron left out in the salt air</summary>
    public required byte Rust { get; init; }

    /// <summary>The seats of the stadium, by section</summary>
    public required byte[] Seats { get; init; }

    /// <summary>The dark sidewalk of the boulevard through downtown, and the pink of the stars set into it</summary>
    public required byte Terrazzo { get; init; }
    public required byte Star { get; init; }

    /// <summary>The sculptures in the park, the exhibits of the gallery this world grew out of</summary>
    public required GalleryMaterials Gallery { get; init; }

    public static CityMaterials Register() => new()
    {
        Asphalt = Block("city.asphalt", 62, 64, 68),
        RoadPaint = Block("city.paint", 232, 232, 222),
        CentreLine = Block("city.centreline", 226, 184, 58),
        Sidewalk = Block("city.sidewalk", 188, 184, 174),
        Concrete = Block("city.concrete", 204, 198, 186),
        Lawn = Block("city.lawn", 96, 150, 70),
        Soil = Block("city.soil", 120, 94, 68),
        Sand = Block("city.sand", 226, 208, 160),
        Sea = Block("city.sea", 44, 96, 152),
        Pool = Block("city.pool", 78, 190, 226, NightLight.Glow),

        Window = Block("city.window", 54, 68, 84, NightLight.Windows(0.42f)),
        Door = Block("city.door", 104, 70, 46),
        Roof = Block("city.roof", 152, 150, 146),
        Tiles = Block("city.tiles", 188, 88, 58),
        Machinery = Block("city.machinery", 118, 120, 124),
        Helipad = Block("city.helipad", 72, 78, 74),

        Stucco = new[]
        {
            Block("city.stucco.white", 238, 234, 224),
            Block("city.stucco.cream", 234, 220, 184),
            Block("city.stucco.peach", 238, 192, 160),
            Block("city.stucco.pink", 232, 176, 176),
            Block("city.stucco.mint", 184, 216, 192),
            Block("city.stucco.sky", 178, 204, 224),
            Block("city.stucco.sand", 212, 192, 150),
        },

        ShopWalls = new[]
        {
            Block("city.shop.beige", 210, 194, 162),
            Block("city.shop.brick", 160, 80, 60),
            Block("city.shop.white", 226, 224, 218),
            Block("city.shop.grey", 150, 152, 156),
            Block("city.shop.teal", 92, 160, 156),
        },

        Awnings = new[]
        {
            Block("city.awning.red", 196, 52, 44),
            Block("city.awning.green", 44, 124, 74),
            Block("city.awning.blue", 44, 84, 166),
            Block("city.awning.yellow", 230, 186, 52),
        },

        TowerGlass = new[]
        {
            Block("city.glass.blue", 82, 118, 150, NightLight.Windows(GlassLit)),
            Block("city.glass.green", 86, 132, 124, NightLight.Windows(GlassLit)),
            Block("city.glass.gold", 178, 152, 100, NightLight.Windows(GlassLit)),
            Block("city.glass.dark", 46, 58, 72, NightLight.Windows(GlassLit)),
        },

        TowerFrame = new[]
        {
            Block("city.frame.steel", 198, 202, 206),
            Block("city.frame.dark", 72, 74, 80),
        },

        TowerStone = new[]
        {
            Block("city.stone.sand", 208, 192, 162),
            Block("city.stone.granite", 154, 118, 108),
            Block("city.stone.white", 226, 226, 222),
        },

        PalmTrunk = Block("city.palm.trunk", 146, 116, 82),
        PalmLeaves = Block("city.palm.leaves", 92, 142, 58),
        Bark = Block("city.bark", 98, 72, 50),
        Leaves = new[]
        {
            Block("city.leaves.oak", 64, 120, 52),
            Block("city.leaves.light", 104, 150, 62),
        },
        Needles = Block("city.needles", 38, 88, 58),
        Shrub = Block("city.shrub", 112, 126, 74),

        SignWhite = Block("city.sign", 246, 246, 240),
        SignGreen = Block("city.sign green", 22, 112, 70),
        Steel = Block("city.steel", 74, 78, 84),
        Copper = Block("city.copper", 78, 124, 112),

        Planks = Block("city.planks", 176, 142, 100),
        PlanksDark = Block("city.planks.dark", 112, 84, 60),
        Lamp = Block("city.lamp", 255, 238, 176, NightLight.Glow),
        Rust = Block("city.rust", 150, 84, 52),

        Seats = new[]
        {
            Block("city.seat.red", 186, 52, 48),
            Block("city.seat.gold", 232, 186, 60),
            Block("city.seat.blue", 44, 84, 160),
        },

        Terrazzo = Block("city.terrazzo", 104, 100, 110),
        Star = Block("city.star", 232, 132, 156),

        Gallery = new GalleryMaterials(
            Plinth: BlockRegistry.Register("gallery.plinth", new Color(158, 154, 146, 255)),
            Marble: BlockRegistry.Register("gallery.marble", new Color(236, 232, 222, 255)),
            Brick: BlockRegistry.Register("gallery.brick", new Color(168, 74, 56, 255)),
            Gold: BlockRegistry.Register("gallery.gold", new Color(232, 184, 64, 255)),
            Wood: BlockRegistry.Register("gallery.wood", new Color(112, 80, 52, 255)),
            Leaves: BlockRegistry.Register("gallery.leaves", new Color(72, 138, 62, 255))),
    };

    /// <summary>Of a tower's glass, the share that is lit after dark: less than of single windows, or a wall of it would be one lamp</summary>
    private const float GlassLit = 0.2f;

    private static byte Block(string name, byte red, byte green, byte blue, NightLight night = default)
        => BlockRegistry.Register(name, new Color(red, green, blue, (byte)255), night: night);
}
