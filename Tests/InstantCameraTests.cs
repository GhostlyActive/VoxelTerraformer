using Games.InstantCamera;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// The city the instant camera plays in. The generator runs on several worker threads at once
/// and in no fixed order, so a chunk may depend on nothing but its coordinate; and a random start
/// is only worth anything if the player can actually stand there.
/// </summary>
public class CityGeneratorTests
{
    private const int Height = 256;

    private static readonly CityGenerator City = new();

    private static byte[] Generate(int chunkX, int chunkZ)
    {
        var blocks = new byte[Chunk.Size * Height * Chunk.Size];
        City.Generate(new ChunkCoord(chunkX, chunkZ), blocks, Height);
        return blocks;
    }

    [Fact]
    public void AChunkComesOutTheSameInAnyOrder()
    {
        byte[] downtown = Generate(0, 0);
        byte[] hills = Generate(-20, -16);
        byte[] downtownAgain = Generate(0, 0);
        byte[] hillsAgain = Generate(-20, -16);

        Assert.Equal(downtown, downtownAgain);
        Assert.Equal(hills, hillsAgain);
    }

    /// <summary>
    /// The peaks are clamped and the tallest towers carry spires; the top row of the world must
    /// stay free. Downtown, where the towers are tallest, every chunk is looked at.
    /// </summary>
    [Fact]
    public void NothingReachesTheTopOfTheWorld()
    {
        for (int chunkZ = -55; chunkZ <= 40; chunkZ++)
        for (int chunkX = -50; chunkX <= 50; chunkX++)
        {
            bool downtown = Math.Abs(chunkX) <= 10 && Math.Abs(chunkZ) <= 10;
            if (!downtown && (chunkX % 5 != 0 || chunkZ % 5 != 0)) continue;

            byte[] blocks = Generate(chunkX, chunkZ);

            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                Assert.Equal(BlockRegistry.Air, blocks[Chunk.Index(x, Height - 1, z)]);
        }
    }

    [Fact]
    public void DowntownHasTowers()
    {
        int tallest = 0;

        for (int chunkZ = -2; chunkZ <= 2; chunkZ++)
        for (int chunkX = -2; chunkX <= 2; chunkX++)
        {
            byte[] blocks = Generate(chunkX, chunkZ);

            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
            {
                int y = Height - 1;
                while (y > 0 && blocks[Chunk.Index(x, y, z)] == BlockRegistry.Air) y--;
                tallest = Math.Max(tallest, y);
            }
        }

        Assert.True(tallest > 150, $"the tallest block downtown is at row {tallest}");
    }

    /// <summary>
    /// Every start stands on solid ground with room for the player above it: not inside a wall,
    /// a crown of leaves or a palm trunk, and not on a roof the search took for the ground.
    /// </summary>
    [Fact]
    public void EveryStartIsOpenGroundToStandOn()
    {
        var random = new Random(2026);

        for (int i = 0; i < 60; i++)
        {
            CityStart start = City.PickStart(random);

            int x = (int)MathF.Floor(start.Feet.X);
            int y = (int)MathF.Floor(start.Feet.Y);
            int z = (int)MathF.Floor(start.Feet.Z);

            int chunkX = (int)MathF.Floor(x / (float)Chunk.Size);
            int chunkZ = (int)MathF.Floor(z / (float)Chunk.Size);
            byte[] blocks = Generate(chunkX, chunkZ);
            int localX = x - chunkX * Chunk.Size;
            int localZ = z - chunkZ * Chunk.Size;

            Assert.False(string.IsNullOrEmpty(start.Place));
            Assert.True(BlockRegistry.IsSolid(blocks[Chunk.Index(localX, y - 1, localZ)]), $"{start.Place} at {start.Feet}: nothing to stand on");
            Assert.Equal(BlockRegistry.Air, blocks[Chunk.Index(localX, y, localZ)]);
            Assert.Equal(BlockRegistry.Air, blocks[Chunk.Index(localX, y + 1, localZ)]);
        }
    }
}

/// <summary>
/// The city's jetpack is there to get the player onto the roofs, and the towers are tall. The
/// numbers were picked for that; this is the flight itself, with the walking player the game uses.
/// </summary>
public class CityJetpackTests
{
    [Fact]
    public void OneTankCarriesThePlayerOverTheTallestTower()
    {
        // The middle of a crossing downtown: nothing overhead
        var street = new System.Numerics.Vector3(48f, CityTerrain.CityLevel, 72f);

        using var world = new VoxelWorld(null, new CityGenerator(), viewDistanceChunks: 2, worldHeight: 256);
        world.EnsureAround(street, 1);

        var settings = new VoxelEngine.Config.TerrainSettings
        {
            JetpackThrust = InstantCameraGame.JetpackThrust,
            JetpackFuelSeconds = InstantCameraGame.JetpackFuelSeconds,
        };

        var player = new VoxelEngine.Input.PlayerController(street, new VoxelEngine.Config.EngineSettings(), settings) { JetpackEnabled = true };

        const float dt = 1f / 60f;
        const int jumpAt = 20;
        float highest = 0f;

        // Standing first, then a jump with the key held until the tank is empty and the climb is over
        for (int frame = 0; frame < 60 * 40; frame++)
        {
            var input = new VoxelEngine.Input.PlayerInput(default, default, false, JumpPressed: frame == jumpAt, JumpHeld: frame >= jumpAt);
            player.Step(world, input, dt);

            if (frame == jumpAt - 1) Assert.True(player.IsGrounded, "the player does not stand on the street");

            float height = player.Position.Y - street.Y;
            if (frame > jumpAt && height < highest - 1f) break;
            highest = MathF.Max(highest, height);
        }

        Assert.Equal(0f, player.Fuel01);
        Assert.True(highest > Tower.MaxHeight + 20f, $"the jetpack turned round at {highest} m, the tallest roof is at {Tower.MaxHeight} m");
    }
}
