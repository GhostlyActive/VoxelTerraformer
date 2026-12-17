using Games.CaveDive;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

public class CaveCrystalTests
{
    private const int Height = 256;
    private const byte Crystal = 200;

    /// <summary>
    /// The generator promises one crystal per 260 wall blocks. Sampling the noise between whole
    /// coordinates once left four of them in 400 chunks, which looks like an empty cave.
    /// </summary>
    [Fact]
    public void CrystalsGrowOnTheWallsAsOftenAsPromised()
    {
        var generator = new CaveGenerator(Crystal, seed: 9001);
        int walls = 0, crystals = 0;

        for (int chunkX = 0; chunkX < 8; chunkX++)
        {
            var blocks = new byte[Chunk.Size * Height * Chunk.Size];
            generator.Generate(new ChunkCoord(chunkX, 0), blocks, Height);

            for (int y = 3; y < Height - 1; y++)
            for (int z = 1; z < Chunk.Size - 1; z++)
            for (int x = 1; x < Chunk.Size - 1; x++)
            {
                byte block = blocks[Chunk.Index(x, y, z)];
                if (BlockRegistry.IsSolid(block) || !TouchesRock(blocks, x, y, z)) continue;

                walls++;
                if (block == Crystal) crystals++;
            }
        }

        Assert.InRange(walls / Math.Max(1, crystals), 200, 320);
    }

    private static bool TouchesRock(byte[] blocks, int x, int y, int z)
        => BlockRegistry.IsSolid(blocks[Chunk.Index(x - 1, y, z)]) || BlockRegistry.IsSolid(blocks[Chunk.Index(x + 1, y, z)]) ||
           BlockRegistry.IsSolid(blocks[Chunk.Index(x, y, z - 1)]) || BlockRegistry.IsSolid(blocks[Chunk.Index(x, y, z + 1)]) ||
           BlockRegistry.IsSolid(blocks[Chunk.Index(x, y - 1, z)]);
}
