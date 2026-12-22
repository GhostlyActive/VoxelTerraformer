using System.Numerics;
using Games.InstantCamera;
using VoxelEngine.Rendering;
using VoxelEngine.World;
using Xunit;

namespace VoxelEngine.Tests;

/// <summary>
/// What the city's own materials do after dark, and where the game finds the lamps whose
/// light falls on the ground around the player.
/// </summary>
public class CityAtNightTests
{
    private const int Ground = 20;

    private sealed class Flat : ITerrainGenerator
    {
        public void Generate(ChunkCoord coord, byte[] blocks, int worldHeight)
        {
            for (int y = 0; y < Ground; y++)
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
                blocks[Chunk.Index(x, y, z)] = BlockRegistry.Stone;
        }
    }

    private static readonly CityMaterials Materials = new CityGenerator().Materials;
    private static readonly Vector3 Player = new(0.5f, Ground, 0.5f);

    /// <summary>A flat world with a lamp wherever one is asked for</summary>
    private static VoxelWorld Dark(params (int X, int Y, int Z)[] lamps)
    {
        var world = new VoxelWorld(null, new Flat(), viewDistanceChunks: 4, worldHeight: 64);
        world.EnsureAround(Player, 4);
        foreach ((int x, int y, int z) in lamps) world.SetBlock(x, y, z, Materials.Lamp);
        return world;
    }

    /// <summary>A lamp every eight metres down a street, five metres up</summary>
    private static (int, int, int)[] Row(int count) => Enumerable.Range(0, count).Select(i => (i * 8, Ground + 5, 3)).ToArray();

    [Fact]
    public void WindowsLampsAndPoolsAreLitAfterDarkAndWallsAreNot()
    {
        Assert.Equal(NightLight.Glow, BlockRegistry.Get(Materials.Lamp).Night);
        Assert.Equal(NightLight.Glow, BlockRegistry.Get(Materials.Pool).Night);

        Assert.InRange(BlockRegistry.Get(Materials.Window).Night.Code, 65, 127);
        Assert.All(Materials.TowerGlass, glass => Assert.InRange(BlockRegistry.Get(glass).Night.Code, 65, 127));

        // Of a wall of glass fewer panes are lit than of single windows
        Assert.All(Materials.TowerGlass, glass => Assert.True(BlockRegistry.Get(glass).Night.Code < BlockRegistry.Get(Materials.Window).Night.Code));

        foreach (byte dark in new[] { Materials.Asphalt, Materials.Concrete, Materials.Sea, Materials.SignWhite, Materials.Steel }.Concat(Materials.Stucco).Concat(Materials.TowerStone))
            Assert.Equal(NightLight.None, BlockRegistry.Get(dark).Night);
    }

    [Fact]
    public void ByDayNoLampGivesLight()
    {
        using VoxelWorld world = Dark(Row(4));
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight> { new(Vector3.Zero, 1f, Vector3.One) };

        night.ReadAll(Player);
        night.Update(lights, Player, glow: 0f, headlights: Player);

        Assert.Empty(lights);
    }

    [Fact]
    public void AtNightTheNearestLampsLightTheGround()
    {
        (int X, int Y, int Z)[] lamps = Row(5).Concat(new[] { (-9, Ground + 5, 3), (-17, Ground + 5, 3), (-25, Ground + 5, 3), (-33, Ground + 5, 3) }).ToArray();
        using VoxelWorld world = Dark(lamps);
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight>();

        night.ReadAll(Player);
        night.Update(lights, Player, glow: 1f);

        Assert.Equal(lamps.Length, night.Known);
        Assert.Equal(NightLights.Most, lights.Count);

        // The nearest ones, each where its lamp is, and none brighter than a nearer one
        float furthestLit = lights.Max(light => Vector3.Distance(light.Position, Player));
        int nearer = lamps.Count(lamp => Vector3.Distance(new Vector3(lamp.X + 0.5f, lamp.Y + 0.5f, lamp.Z + 0.5f), Player) <= furthestLit + 0.01f);
        Assert.Equal(NightLights.Most, nearer);

        Assert.All(lights, light => Assert.Contains(lamps, lamp => new Vector3(lamp.X + 0.5f, lamp.Y + 0.5f, lamp.Z + 0.5f) == light.Position));

        for (int i = 1; i < lights.Count; i++)
            Assert.True(lights[i].Color.X <= lights[i - 1].Color.X + 1e-4f);

        // The last one let in is about to lose its place, and has faded most of the way
        Assert.True(lights[^1].Color.X < lights[0].Color.X * 0.75f);
        Assert.True(lights[0].Color.X > 1f);
    }

    [Fact]
    public void TheLightsDimWithTheDusk()
    {
        using VoxelWorld world = Dark(Row(2));
        var night = new NightLights(world, Materials.Lamp);
        var dusk = new List<PointLight>();
        var dark = new List<PointLight>();

        night.ReadAll(Player);
        night.Update(dusk, Player, glow: 0.25f);
        night.Update(dark, Player, glow: 1f);

        Assert.Equal(dark.Count, dusk.Count);
        Assert.Equal(dark[0].Color.X * 0.25f, dusk[0].Color.X, 3);
    }

    /// <summary>The world is read a slice or two a frame: within a second of frames every lamp in reach is known</summary>
    [Fact]
    public void TheLampsAroundThePlayerAreFoundWithinASecond()
    {
        (int, int, int)[] lamps = { (30, Ground + 5, 20), (-40, Ground + 3, -35), (2, Ground + 12, 2), (NightLights.Reach, Ground + 2, -NightLights.Reach) };
        using VoxelWorld world = Dark(lamps.Concat(new[] { (NightLights.Reach + 30, Ground + 5, 0), (0, Ground + 40, 0) }).ToArray());
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight>();

        for (int frame = 0; frame < 60; frame++) night.Update(lights, Player, glow: 1f);

        // Those in reach, and not the one too far off or the one high overhead
        Assert.Equal(lamps.Length, night.Known);
    }

    [Fact]
    public void ALampAPhotographTookAwayGoesDarkAndOnePutDownComesOn()
    {
        using VoxelWorld world = Dark((6, Ground + 5, 3), (14, Ground + 5, 3));
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight>();

        night.ReadAll(Player);
        night.Update(lights, Player, glow: 1f);
        Assert.Equal(2, lights.Count);

        world.SetBlock(6, Ground + 5, 3, BlockRegistry.Air);
        world.SetBlock(-10, Ground + 4, -6, Materials.Lamp);

        for (int frame = 0; frame < 60; frame++) night.Update(lights, Player, glow: 1f);

        Assert.Equal(2, lights.Count);
        Assert.DoesNotContain(lights, light => light.Position == new Vector3(6.5f, Ground + 5.5f, 3.5f));
        Assert.Contains(lights, light => light.Position == new Vector3(-9.5f, Ground + 4.5f, -5.5f));
    }

    [Fact]
    public void ABankOfLampsIsOneLight()
    {
        var bank = new List<(int, int, int)>();
        for (int z = 8; z < 11; z++)
        for (int x = 8; x < 11; x++)
            bank.Add((x, Ground + 9, z));

        using VoxelWorld world = Dark(bank.ToArray());
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight>();

        night.ReadAll(Player);
        night.Update(lights, Player, glow: 1f);

        Assert.Single(lights);
    }

    [Fact]
    public void WalkingOnLeavesTheLampsBehind()
    {
        using VoxelWorld world = Dark(Row(3));
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight>();

        night.ReadAll(Player);
        Assert.Equal(3, night.Known);

        Vector3 away = Player + new Vector3(0f, 0f, NightLights.Reach + 20f);
        night.Update(lights, away, glow: 1f);

        Assert.Equal(0, night.Known);
        Assert.Empty(lights);
    }

    [Fact]
    public void ALampFadesToNothingBeforeItLosesItsPlace()
    {
        const float edge = 30f;

        Assert.Equal(1f, NightLights.Fade(0f, edge));
        Assert.Equal(1f, NightLights.Fade(edge * 0.6f, edge));
        Assert.Equal(0f, NightLights.Fade(edge, edge));
        Assert.Equal(0f, NightLights.Fade(edge + 5f, edge));

        for (float distance = 0f; distance < edge; distance += 0.5f)
            Assert.True(NightLights.Fade(distance, edge) >= NightLights.Fade(distance + 0.5f, edge));

        // No jump at the edge: a step from it the light is next to nothing
        Assert.True(NightLights.Fade(edge - 0.3f, edge) < 0.01f);
    }

    [Fact]
    public void TheHeadlightsOfTheCarShineAheadOfItAtNight()
    {
        using VoxelWorld world = Dark(Row(8));
        var night = new NightLights(world, Materials.Lamp);
        var lights = new List<PointLight>();
        var ahead = new Vector3(7f, Ground + 1.2f, 0f);

        night.ReadAll(Player);
        night.Update(lights, Player, glow: 1f, headlights: ahead);

        // With the lamps, never more than the shader has places for
        Assert.Equal(ahead, lights[0].Position);
        Assert.True(lights.Count <= TerrainShader.MaxPointLights);
        Assert.Equal(NightLights.Most + 1, lights.Count);
    }

    [Fact]
    public void AFloodlightComesOnAsThePlayerComesNear()
    {
        var flood = new PointLight(new Vector3(0f, Ground + 28f, 300f), 80f, new Vector3(1.5f));
        using VoxelWorld world = Dark();
        var night = new NightLights(world, Materials.Lamp, new[] { flood });
        var lights = new List<PointLight>();

        night.Update(lights, Player, glow: 1f);
        Assert.Empty(lights);

        // Closing in: first faint, then full, and always where the floodlight is
        night.Update(lights, new Vector3(0f, Ground, 190f), glow: 1f);
        float faint = Assert.Single(lights).Color.X;
        Assert.InRange(faint, 0.01f, 1.4f);

        night.Update(lights, new Vector3(0f, Ground, 280f), glow: 1f);
        Assert.Equal(1.5f, Assert.Single(lights).Color.X, 3);
        Assert.Equal(flood.Position, lights[0].Position);

        night.Update(lights, new Vector3(0f, Ground, 280f), glow: 0f);
        Assert.Empty(lights);
    }

    [Fact]
    public void TheStadiumIsTheOneSightWithAFloodlightAndItHangsOverThePitch()
    {
        var city = new CityGenerator();
        PointLight flood = Assert.Single(city.Landmarks.Select(landmark => landmark.Floodlight).OfType<PointLight>());

        Stadium stadium = city.Landmark<Stadium>();
        Vector3 pitch = stadium.Start!.Value.Feet;

        Assert.True(Vector2.Distance(new Vector2(flood.Position.X, flood.Position.Z), new Vector2(pitch.X, pitch.Z)) < 20f);
        Assert.True(flood.Position.Y > pitch.Y + 18f);
        Assert.True(flood.Range > 60f);
    }
}
