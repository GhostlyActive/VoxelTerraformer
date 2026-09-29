using Raylib_cs;
using System.Numerics;
using VoxelEngine.World;

namespace VoxelEngine.Rendering;

/// <summary>
/// Draws <see cref="VoxelBody"/> objects and holds their GPU meshes, one per sub-chunk. A hit only
/// dirties the sub-chunks it touched, so a shot into a planet of a hundred voxels across rebuilds
/// a few thousand voxels instead of a million.
/// </summary>
public sealed class VoxelBodyRenderer : IDisposable
{
    /// <summary>Sub-chunks remeshed per frame while the game is running</summary>
    private const int MaxRebuildsPerFrame = 24;

    /// <summary>
    /// Main-thread milliseconds per frame the remeshing may take; one sub-chunk always goes
    /// through. A block sub-chunk of a planet costs little, a smooth one full of sub-voxel shapes
    /// a lot, and a count alone let a mode switch stall a frame for a tenth of a second.
    /// </summary>
    private const double RebuildBudgetMs = 6.0;

    private sealed class Entry
    {
        public required GpuMesh[]?[] Parts { get; init; }

        /// <summary>Sub-chunks a worker is meshing for <see cref="Prepare"/>, and what came out of each</summary>
        public Task<(int Chunk, ChunkMeshData[] Data)[]>? Pending { get; set; }

        /// <summary>The look the pending meshes were started in; a switch meanwhile makes them useless</summary>
        public bool PendingSmooth { get; set; }
    }

    private readonly Dictionary<VoxelBody, Entry> _entries = new();
    private readonly MeshBuilder _builder = new();
    private int _rebuildsThisFrame;
    private long _frameStarted;
    private TerrainMode _mode = TerrainMode.Blocks;

    /// <summary>
    /// The look the bodies are meshed in: hard-edged for Blocks and Sculpt, marching cubes for
    /// Smooth. A change remeshes every body over the next frames.
    /// </summary>
    public TerrainMode Mode
    {
        get => _mode;
        set
        {
            bool remesh = (value == TerrainMode.Smooth) != (_mode == TerrainMode.Smooth);
            _mode = value;

            if (remesh)
                foreach (VoxelBody body in _entries.Keys)
                    body.MarkAllDirty();
        }
    }

    /// <summary>Call at the start of every frame; resets the meshing budget</summary>
    public void BeginFrame()
    {
        _rebuildsThisFrame = 0;
        _frameStarted = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private bool RebuildAllowed()
        => _rebuildsThisFrame < MaxRebuildsPerFrame &&
           (_rebuildsThisFrame == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_frameStarted).TotalMilliseconds < RebuildBudgetMs);

    /// <summary>
    /// Mesh a whole body up front, ignoring the per-frame budget. Meant for loading: without it a
    /// fresh system would visibly pop into existence over the first second.
    /// </summary>
    public void Prewarm(VoxelBody body)
    {
        Entry entry = EntryFor(body);

        if (entry.Pending != null)
        {
            entry.Pending.Wait();
            FinishPending(body, entry);
        }

        for (int i = 0; i < body.ChunkCount; i++)
        {
            if (!body.IsChunkDirty(i)) continue;

            Rebuild(body, entry, i);
            body.MarkChunkClean(i);
        }
    }

    /// <summary>
    /// Draw a body. The light is set per body, because out in space every sphere is hit by the sun
    /// from a different direction. <paramref name="shadowCasters"/> are spheres that can block that
    /// sunlight (xyz centre, w radius) — that is how a moon puts a shadow on its planet.
    /// <paramref name="fogColor"/> is what distant faces fade into: black in vacuum, the sky
    /// inside an atmosphere.
    /// </summary>
    public void Draw(
        VoxelBody body,
        TerrainShader shader,
        Vector3 sunPosition,
        Vector3 sunColor,
        Vector3 ambient,
        Vector3 cameraPosition,
        ReadOnlySpan<Vector4> shadowCasters,
        ReadOnlySpan<PointLight> lights = default,
        Color fogColor = default)
    {
        Vector3 toBody = body.Position - sunPosition;
        Vector3 sunDirection = toBody.LengthSquared() < 1e-6f ? Vector3.UnitY : Vector3.Normalize(toBody);

        shader.SetLighting(sunDirection, sunColor, ambient, fogColor, cameraPosition);
        shader.SetShadowCasters(shadowCasters);
        if (lights.Length > 0) shader.SetPointLights(lights);

        Draw(body, shader);
    }

    /// <summary>
    /// Draw a body in the light the shader already holds: for bodies standing in a terrain scene,
    /// which share its sun, fog and lamps.
    /// </summary>
    public void Draw(VoxelBody body, TerrainShader shader)
    {
        Entry entry = EntryFor(body);
        Matrix4x4 transform = TransformOf(body);

        RebuildWithinBudget(body, entry);

        // Smooth terrain carries no face shade either, so a smooth body goes without
        shader.SetWorldShade(body.WorldShade && _mode != TerrainMode.Smooth);
        MeshDrawer.Begin(shader.Shader);

        for (int i = 0; i < body.ChunkCount; i++)
        {
            GpuMesh[]? parts = entry.Parts[i];
            if (parts == null) continue;

            foreach (GpuMesh part in parts)
                MeshDrawer.Draw(part, transform);
        }

        MeshDrawer.End();
        shader.SetWorldShade(false);
    }

    /// <summary>
    /// Mesh a body that is about to appear on a worker thread, without drawing it: call it every
    /// frame until it returns true. The worker reads the body, so it must not change until then.
    /// A sub-chunk full of sub-voxel shapes takes tens of milliseconds, which on the main thread
    /// would be a stall for every one of them.
    /// </summary>
    public bool Prepare(VoxelBody body)
    {
        Entry entry = EntryFor(body);
        if (entry.Pending != null && !FinishPending(body, entry)) return false;

        var dirty = new List<int>();
        for (int i = 0; i < body.ChunkCount; i++)
            if (body.IsChunkDirty(i)) dirty.Add(i);

        if (dirty.Count == 0) return true;

        bool smooth = _mode == TerrainMode.Smooth;
        entry.PendingSmooth = smooth;
        entry.Pending = Task.Run(() =>
        {
            // The meshers keep their scratch per thread; the builder is this worker's own
            var builder = new MeshBuilder();
            var built = new (int Chunk, ChunkMeshData[] Data)[dirty.Count];

            for (int n = 0; n < dirty.Count; n++)
            {
                (int originX, int originY, int originZ) = body.ChunkOrigin(dirty[n]);
                built[n] = (dirty[n], VoxelBodyMesher.Build(builder, body, originX, originY, originZ, smooth));
            }

            return built;
        });

        return false;
    }

    /// <summary>Uploads what a worker built once it is done; false while it is still at work</summary>
    private bool FinishPending(VoxelBody body, Entry entry)
    {
        Task<(int Chunk, ChunkMeshData[] Data)[]> pending = entry.Pending!;
        if (!pending.IsCompleted) return false;

        entry.Pending = null;

        // After a mode switch the meshes have the wrong look; the sub-chunks are still dirty and go again
        if (entry.PendingSmooth != (_mode == TerrainMode.Smooth)) return true;

        foreach ((int chunk, ChunkMeshData[] data) in pending.Result)
        {
            Upload(entry, chunk, data);
            body.MarkChunkClean(chunk);
        }

        return true;
    }

    private bool RebuildWithinBudget(VoxelBody body, Entry entry)
    {
        bool complete = true;

        for (int i = 0; i < body.ChunkCount; i++)
        {
            if (!body.IsChunkDirty(i)) continue;

            if (!RebuildAllowed())
            {
                complete = false;
                continue;
            }

            _rebuildsThisFrame++;
            Rebuild(body, entry, i);
            body.MarkChunkClean(i);
        }

        return complete;
    }

    /// <summary>Model matrix: grid centre to the origin, scale, rotate, then out to the world position</summary>
    internal static Matrix4x4 TransformOf(VoxelBody body)
    {
        float half = body.Size * 0.5f;

        return Raymath.MatrixMultiply(
            Raymath.MatrixMultiply(
                Raymath.MatrixTranslate(-half, -half, -half),
                Raymath.MatrixScale(body.VoxelScale, body.VoxelScale, body.VoxelScale)),
            Raymath.MatrixMultiply(
                Raymath.QuaternionToMatrix(body.Rotation),
                Raymath.MatrixTranslate(body.Position.X, body.Position.Y, body.Position.Z)));
    }

    /// <summary>Release a body's meshes, for a body that has left the scene</summary>
    public void Remove(VoxelBody body)
    {
        if (!_entries.Remove(body, out Entry? entry)) return;

        for (int i = 0; i < entry.Parts.Length; i++)
            Free(entry, i);
    }

    private Entry EntryFor(VoxelBody body)
    {
        if (_entries.TryGetValue(body, out Entry? entry)) return entry;

        entry = new Entry { Parts = new GpuMesh[]?[body.ChunkCount] };
        _entries[body] = entry;

        return entry;
    }

    private void Rebuild(VoxelBody body, Entry entry, int chunkIndex)
    {
        (int originX, int originY, int originZ) = body.ChunkOrigin(chunkIndex);
        Upload(entry, chunkIndex, VoxelBodyMesher.Build(_builder, body, originX, originY, originZ, _mode == TerrainMode.Smooth));
    }

    private static void Upload(Entry entry, int chunkIndex, ChunkMeshData[] data)
    {
        Free(entry, chunkIndex);

        if (data.Length == 0) return;

        var parts = new GpuMesh[data.Length];
        for (int i = 0; i < data.Length; i++)
            parts[i] = new GpuMesh(data[i].Vertices.AsSpan(0, data[i].VertexCount), data[i].Indices.AsSpan(0, data[i].IndexCount));

        entry.Parts[chunkIndex] = parts;
    }

    private static void Free(Entry entry, int chunkIndex)
    {
        GpuMesh[]? parts = entry.Parts[chunkIndex];
        if (parts == null) return;

        foreach (GpuMesh part in parts) part.Dispose();
        entry.Parts[chunkIndex] = null;
    }

    public void Dispose()
    {
        foreach (Entry entry in _entries.Values)
            for (int i = 0; i < entry.Parts.Length; i++)
                Free(entry, i);

        _entries.Clear();
    }
}
