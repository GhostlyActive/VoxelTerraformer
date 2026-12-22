using Raylib_cs;
using VoxelEngine.Rendering;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// Night lights in the engine: a block says what it does after dark, the meshers hand that to
/// every vertex of it, and the shader turns it on as the daylight goes. What the shader draws
/// cannot be tested here; that the right number reaches it can.
/// </summary>
public class NightLightTests
{
    private const int WorldHeight = 32;

    private static readonly Color Pale = new(250, 240, 200, 255);
    private static readonly byte Lamp = BlockRegistry.Register("test.night.lamp", Pale, night: NightLight.Glow);
    private static readonly byte Pane = BlockRegistry.Register("test.night.pane", new Color(60, 70, 90, 255), night: NightLight.Windows(0.4f));
    private static readonly byte Plain = BlockRegistry.Register("test.night.plain", Pale);

    private static byte[] Blocks(params (int X, int Y, int Z, byte Id)[] blocks)
    {
        var padded = new byte[ChunkMesher.PaddedLength(WorldHeight)];
        foreach ((int x, int y, int z, byte id) in blocks) padded[ChunkMesher.Index(x, y, z)] = id;
        return padded;
    }

    private static List<TerrainVertex> Vertices(ChunkMeshData[] mesh)
        => mesh.SelectMany(part => part.Vertices.Take(part.VertexCount)).ToList();

    private static bool Within(TerrainVertex vertex, int x, int y, int z)
        => vertex.X >= x && vertex.X <= x + 1 && vertex.Y >= y && vertex.Y <= y + 1 && vertex.Z >= z && vertex.Z <= z + 1;

    [Fact]
    public void ALampAndAWindowAreToldApartAndAWindowCarriesItsShare()
    {
        Assert.Equal(0, NightLight.None.Code);
        Assert.Equal(default, NightLight.None);

        // Seven bits: that is what the fourth byte of the normal carries to the shader
        Assert.InRange(NightLight.Glow.Code, 1, 63);
        Assert.InRange(NightLight.Windows(0.2f).Code, 65, 127);
        Assert.InRange(NightLight.Windows(1f).Code, 65, 127);
        Assert.InRange(NightLight.Windows(7f).Code, 65, 127);

        Assert.True(NightLight.Windows(0.2f).Code < NightLight.Windows(0.6f).Code);
        Assert.NotEqual(NightLight.Glow, NightLight.Windows(1f));

        // A window is a window even if next to none of them is lit
        Assert.InRange(NightLight.Windows(0f).Code, 65, 127);
    }

    [Fact]
    public void ABlockKeepsTheNightLightItWasRegisteredWith()
    {
        Assert.Equal(NightLight.Glow, BlockRegistry.Get(Lamp).Night);
        Assert.Equal(NightLight.Windows(0.4f), BlockRegistry.Get(Pane).Night);
        Assert.Equal(NightLight.None, BlockRegistry.Get(Plain).Night);
        Assert.Equal(NightLight.None, BlockRegistry.Get(BlockRegistry.Stone).Night);

        // The same again is the same block; the same name with another light is a clash
        Assert.Equal(Lamp, BlockRegistry.Register("test.night.lamp", Pale, night: NightLight.Glow));
        Assert.Throws<InvalidOperationException>(() => BlockRegistry.Register("test.night.lamp", Pale, night: NightLight.Windows(0.5f)));
        Assert.Throws<InvalidOperationException>(() => BlockRegistry.Register("test.night.lamp", Pale));
    }

    [Fact]
    public void TheMeshCarriesTheNightLightOfEveryBlock()
    {
        byte[] padded = Blocks((5, 6, 5, Lamp), (9, 6, 9, Pane), (13, 6, 13, BlockRegistry.Stone));
        List<TerrainVertex> vertices = Vertices(ChunkMesher.Build(new MeshBuilder(), padded, new Dictionary<int, byte[]>(), WorldHeight, 0, 0));

        // Three cubes in the air: six faces of four corners each
        Assert.Equal(3 * 24, vertices.Count);

        Assert.All(vertices.Where(vertex => Within(vertex, 5, 6, 5)), vertex => Assert.Equal(NightLight.Glow.Code, vertex.Night));
        Assert.All(vertices.Where(vertex => Within(vertex, 9, 6, 9)), vertex => Assert.Equal(NightLight.Windows(0.4f).Code, vertex.Night));
        Assert.All(vertices.Where(vertex => Within(vertex, 13, 6, 13)), vertex => Assert.Equal(0, vertex.Night));
    }

    /// <summary>The greedy mesher merges faces that look alike; two that differ only after dark must stay two</summary>
    [Fact]
    public void BlocksThatDifferOnlyAtNightAreNotMergedIntoOneFace()
    {
        int Count(byte left, byte right)
            => Vertices(ChunkMesher.Build(new MeshBuilder(), Blocks((5, 6, 5, left), (6, 6, 5, right)), new Dictionary<int, byte[]>(), WorldHeight, 0, 0)).Count;

        int alike = Count(Plain, Plain);
        int unlike = Count(Plain, Lamp);

        Assert.True(unlike > alike, $"{unlike} vertices for a lamp beside a plain block, {alike} for two plain ones");

        List<TerrainVertex> vertices = Vertices(ChunkMesher.Build(new MeshBuilder(), Blocks((5, 6, 5, Plain), (6, 6, 5, Lamp)), new Dictionary<int, byte[]>(), WorldHeight, 0, 0));
        Assert.All(vertices.Where(vertex => vertex.X < 6f), vertex => Assert.Equal(0, vertex.Night));
        Assert.All(vertices.Where(vertex => vertex.X > 6f), vertex => Assert.Equal(NightLight.Glow.Code, vertex.Night));
    }

    [Fact]
    public void ARefinedBlockKeepsItsNightLight()
    {
        byte[] padded = Blocks((5, 6, 5, Lamp));

        // Half the block carved away: what is left is meshed cell by cell
        byte[] field = SubVoxels.NewFull();
        for (int i = 0; i < field.Length / 2; i++) field[i] = 0;
        var refinements = new Dictionary<int, byte[]> { [ChunkMesher.Index(5, 6, 5)] = field };

        List<TerrainVertex> vertices = Vertices(ChunkMesher.Build(new MeshBuilder(), padded, refinements, WorldHeight, 0, 0));

        Assert.NotEmpty(vertices);
        Assert.All(vertices, vertex => Assert.Equal(NightLight.Glow.Code, vertex.Night));
    }

    [Fact]
    public void TheSmoothMeshCarriesItToo()
    {
        var blocks = new List<(int, int, int, byte)>();
        for (int z = 2; z < 30; z++)
        for (int x = 2; x < 30; x++)
            blocks.Add((x, 5, z, x < 16 ? Lamp : BlockRegistry.Stone));

        List<TerrainVertex> vertices = Vertices(SmoothChunkMesher.Build(new MeshBuilder(), Blocks(blocks.ToArray()), new Dictionary<int, byte[]>(), WorldHeight, 0, 0));

        Assert.All(vertices.Where(vertex => vertex.X < 14f), vertex => Assert.Equal(NightLight.Glow.Code, vertex.Night));
        Assert.All(vertices.Where(vertex => vertex.X > 18f), vertex => Assert.Equal(0, vertex.Night));
        Assert.Contains(vertices, vertex => vertex.X < 14f);
        Assert.Contains(vertices, vertex => vertex.X > 18f);
    }

    [Fact]
    public void TheLightsComeOnAsTheDaylightGoes()
    {
        Assert.Equal(0f, TerrainShader.NightGlowAt(1f));
        Assert.Equal(0f, TerrainShader.NightGlowAt(0.6f));
        Assert.Equal(1f, TerrainShader.NightGlowAt(0.15f));
        Assert.Equal(1f, TerrainShader.NightGlowAt(0f));

        for (float daylight = 0f; daylight < 1f; daylight += 0.01f)
        {
            Assert.True(TerrainShader.NightGlowAt(daylight) >= TerrainShader.NightGlowAt(daylight + 0.01f));
            Assert.InRange(TerrainShader.NightGlowAt(daylight), 0f, 1f);
        }

        // Half on at dusk, when the sky is orange
        Assert.InRange(TerrainShader.NightGlowAt(0.375f), 0.4f, 0.6f);
    }
}
