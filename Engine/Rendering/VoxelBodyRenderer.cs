using Raylib_cs;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using VoxelEngine.World;

namespace VoxelEngine.Rendering;

/// <summary>
/// Draws <see cref="VoxelBody"/> objects and holds their GPU meshes, one per sub-chunk. A hit only
/// dirties the sub-chunks it touched, so a shot into a planet of a hundred voxels across rebuilds
/// a few thousand voxels instead of a million.
///
/// A body with many sub-chunks to mesh, a piece of terrain a kilometre long or everything at once
/// after a mode switch, goes to worker threads: they mesh side by side, and the main thread hands
/// the results to the GPU a few milliseconds' worth per frame. Workers only read a body, and a
/// body that is about to change stops them first, through <see cref="VoxelBody.Changing"/>.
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

    /// <summary>
    /// Main-thread milliseconds per frame for handing meshes from the workers to the GPU; one
    /// always goes through. A deep photograph is a hundred megabytes of them, and all at once
    /// that is a frame the player sees.
    /// </summary>
    private const double UploadBudgetMs = 4.0;

    /// <summary>Dirty sub-chunks from which on a body in the scene is remeshed by workers instead of within the frame</summary>
    private const int BackgroundThreshold = 16;

    /// <summary>Workers meshing one body side by side; the terrain's own meshing and loading keep the rest</summary>
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);

    private sealed class Entry
    {
        public required GpuMesh[]?[] Parts { get; init; }

        /// <summary>
        /// The sub-chunks that have a mesh, so a frame draws those without going through the
        /// tens of thousands of a large body that have none; <see cref="Slot"/> says where each
        /// stands in the list, or -1.
        /// </summary>
        public List<int> Meshed { get; } = new();

        public required int[] Slot { get; init; }

        /// <summary>The body's sub-chunks that workers are meshing or have meshed, until all of it is uploaded</summary>
        public Batch? Pending { get; set; }
    }

    /// <summary>Sub-chunks of one body with workers, and what they finished, waiting for the main thread</summary>
    private sealed class Batch
    {
        public Task Work { get; set; } = Task.CompletedTask;

        public CancellationTokenSource Cancel { get; } = new();

        public ConcurrentQueue<(int Chunk, ChunkMeshData[] Data)> Built { get; } = new();

        /// <summary>The first thing that went wrong in a worker; its sub-chunk is left without a mesh</summary>
        public Exception? Failure { get; set; }
    }

    private readonly Dictionary<VoxelBody, Entry> _entries = new();
    private readonly MeshBuilder _builder = new();
    private int _rebuildsThisFrame;
    private long _frameStarted;
    private long _uploadTicks;
    private TerrainMode _mode = TerrainMode.Blocks;

    /// <summary>Bytes the meshes of all bodies take on the GPU</summary>
    public long GpuBytes { get; private set; }

    /// <summary>Triangles in the meshes of all bodies, drawn or not</summary>
    public long Triangles { get; private set; }

    /// <summary>
    /// Let workers remesh the bodies that are drawn, too, once many of their sub-chunks are dirty:
    /// a cut through a large piece, or every piece at once when the look changes. Off, a drawn
    /// body is only ever rebuilt within the frame's budget, as suits a game that carves its bodies
    /// a little every frame and would keep interrupting the workers.
    /// </summary>
    public bool BackgroundRebuilds { get; init; }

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

            if (!remesh) return;

            // What the workers are building has the old look
            foreach (VoxelBody body in _entries.Keys.ToList())
            {
                Interrupt(body);
                body.MarkAllDirty();
            }
        }
    }

    /// <summary>Call at the start of every frame; resets the meshing and upload budgets</summary>
    public void BeginFrame()
    {
        _rebuildsThisFrame = 0;
        _uploadTicks = 0;
        _frameStarted = Stopwatch.GetTimestamp();
    }

    private bool RebuildAllowed()
        => _rebuildsThisFrame < MaxRebuildsPerFrame &&
           (_rebuildsThisFrame == 0 || Stopwatch.GetElapsedTime(_frameStarted).TotalMilliseconds < RebuildBudgetMs);

    /// <summary>
    /// Mesh a whole body up front, ignoring the per-frame budget. Meant for loading: without it a
    /// fresh system would visibly pop into existence over the first second.
    /// </summary>
    public void Prewarm(VoxelBody body)
    {
        Entry entry = EntryFor(body);

        if (entry.Pending is { } batch)
        {
            batch.Work.Wait();
            UploadBuilt(body, entry, batch, withinBudget: false);
            Close(body, entry, batch);
        }

        if (body.DirtyChunkCount == 0) return;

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
        => Draw(body, shader, null, default, float.PositiveInfinity);

    /// <summary>
    /// The same, leaving out the sub-chunks the camera cannot see: those outside
    /// <paramref name="view"/> and those further than <paramref name="maxDistance"/> from
    /// <paramref name="eye"/>, where the fog has closed. Of a piece a kilometre long that is
    /// most of them most of the time.
    /// </summary>
    public void Draw(VoxelBody body, TerrainShader shader, Frustum? view, Vector3 eye, float maxDistance)
    {
        Entry entry = EntryFor(body);

        Remesh(body, entry);

        shader.SetWorldShade(WorldShadeOf(body));
        MeshDrawer.Begin(shader.Shader);
        DrawMeshed(body, entry, view, eye, maxDistance);
        MeshDrawer.End();
        shader.SetWorldShade(false);
    }

    /// <summary>
    /// Draws the bodies that stand in a terrain scene, all in its light: those
    /// <paramref name="view"/> can see and the fog has not closed over, by the same rule as
    /// their sub-chunks. The shader is bound once for all of them: bound and unbound for each,
    /// a few hundred small pieces cost more than the triangles they are made of.
    /// </summary>
    public void Draw(IReadOnlyList<VoxelBody> bodies, TerrainShader shader, Frustum view, Vector3 eye, float maxDistance)
    {
        bool begun = false;
        bool shaded = false;

        foreach (VoxelBody body in bodies)
        {
            float radius = body.BoundingRadius;
            float furthest = maxDistance + radius;
            if (Vector3.DistanceSquared(body.Position, eye) > furthest * furthest) continue;

            var around = new Vector3(radius);
            if (!view.Intersects(body.Position - around, body.Position + around)) continue;

            Entry entry = EntryFor(body);
            Remesh(body, entry);
            if (entry.Meshed.Count == 0) continue;

            bool shade = WorldShadeOf(body);
            if (!begun || shade != shaded) shader.SetWorldShade(shade);
            if (!begun) MeshDrawer.Begin(shader.Shader);

            begun = true;
            shaded = shade;

            DrawMeshed(body, entry, view, eye, maxDistance);
        }

        if (!begun) return;

        MeshDrawer.End();
        shader.SetWorldShade(false);
    }

    /// <summary>Smooth terrain carries no face shade either, so a smooth body goes without</summary>
    private bool WorldShadeOf(VoxelBody body) => body.WorldShade && _mode != TerrainMode.Smooth;

    /// <summary>Draws a body's meshes with the shader the <see cref="MeshDrawer"/> has bound</summary>
    private static void DrawMeshed(VoxelBody body, Entry entry, Frustum? view, Vector3 eye, float maxDistance)
    {
        MeshDrawer.SetTransform(TransformOf(body));

        // A sub-chunk's place in the world, from the corner of the grid and the step per voxel
        Quaternion rotation = body.Rotation;
        Vector3 corner = body.ToWorld(Vector3.Zero);
        Vector3 stepX = Vector3.Transform(Vector3.UnitX, rotation) * body.VoxelScale;
        Vector3 stepY = Vector3.Transform(Vector3.UnitY, rotation) * body.VoxelScale;
        Vector3 stepZ = Vector3.Transform(Vector3.UnitZ, rotation) * body.VoxelScale;

        const float half = VoxelBody.ChunkSize * 0.5f;
        float radius = half * MathF.Sqrt(3f) * body.VoxelScale;
        var reach = new Vector3(radius);
        float furthest = maxDistance + radius;

        foreach (int chunk in entry.Meshed)
        {
            if (view is { } frustum)
            {
                (int x, int y, int z) = body.ChunkOrigin(chunk);
                Vector3 centre = corner + stepX * (x + half) + stepY * (y + half) + stepZ * (z + half);

                if (Vector3.DistanceSquared(centre, eye) > furthest * furthest) continue;
                if (!frustum.Intersects(centre - reach, centre + reach)) continue;
            }

            foreach (GpuMesh part in entry.Parts[chunk]!)
                MeshDrawer.Draw(part);
        }
    }

    /// <summary>
    /// Mesh a body that is about to appear on worker threads, without drawing it: call it every
    /// frame until it returns true. A sub-chunk full of sub-voxel shapes takes tens of
    /// milliseconds, which on the main thread would be a stall for every one of them.
    /// </summary>
    public bool Prepare(VoxelBody body) => RemeshInBackground(body, EntryFor(body));

    /// <summary>Brings a drawn body's meshes up to date: by workers when there is a lot to do, else within the frame's budget</summary>
    private void Remesh(VoxelBody body, Entry entry)
    {
        if (entry.Pending == null && body.DirtyChunkCount == 0) return;

        if (entry.Pending != null || (BackgroundRebuilds && body.DirtyChunkCount > BackgroundThreshold))
            RemeshInBackground(body, entry);
        else
            RebuildWithinBudget(body, entry);
    }

    /// <summary>
    /// One frame's step of meshing a body on workers: uploads what they finished, within the
    /// budget, and sets them to work when sub-chunks are dirty and none are at it. True once
    /// nothing is dirty and nothing waits.
    /// </summary>
    private bool RemeshInBackground(VoxelBody body, Entry entry)
    {
        if (entry.Pending is { } batch)
        {
            UploadBuilt(body, entry, batch, withinBudget: true);
            if (!batch.Work.IsCompleted || !batch.Built.IsEmpty) return false;

            Close(body, entry, batch);
        }

        if (body.DirtyChunkCount == 0) return true;

        List<int> dirty = TakeDirty(body, entry);
        if (dirty.Count == 0) return true;

        entry.Pending = StartWorkers(body, dirty);
        return false;
    }

    /// <summary>
    /// The dirty sub-chunks that need meshing. One through which no surface can run is settled on
    /// the spot instead: whatever mesh it had goes, and it is clean.
    /// </summary>
    private List<int> TakeDirty(VoxelBody body, Entry entry)
    {
        var dirty = new List<int>();

        for (int i = 0; i < body.ChunkCount; i++)
        {
            if (!body.IsChunkDirty(i)) continue;

            (int x, int y, int z) = body.ChunkOrigin(i);
            if (body.IsSurfaceFree(x, y, z))
            {
                Free(entry, i);
                body.MarkChunkClean(i);
                continue;
            }

            dirty.Add(i);
        }

        return dirty;
    }

    private Batch StartWorkers(VoxelBody body, List<int> dirty)
    {
        var batch = new Batch();
        bool smooth = _mode == TerrainMode.Smooth;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Workers, CancellationToken = batch.Cancel.Token };

        batch.Work = Task.Run(() =>
        {
            try
            {
                // The meshers keep their scratch per thread; each worker has a builder of its own
                Parallel.ForEach(dirty, options, () => new MeshBuilder(), (chunk, _, builder) =>
                {
                    (int x, int y, int z) = body.ChunkOrigin(chunk);
                    ChunkMeshData[] data;

                    try
                    {
                        data = VoxelBodyMesher.Build(builder, body, x, y, z, smooth);
                    }
                    catch (Exception failure)
                    {
                        // A sub-chunk without a mesh is a hole in a piece; an exception out of a
                        // worker would be the end of the game. It is reported when the batch closes.
                        batch.Failure ??= failure;
                        data = Array.Empty<ChunkMeshData>();
                    }

                    batch.Built.Enqueue((chunk, data));
                    return builder;
                }, _ => { });
            }
            catch (OperationCanceledException)
            {
                // The body changed or left the scene. What was not built is still marked dirty.
            }
            catch (Exception failure)
            {
                batch.Failure ??= failure;
            }
        });

        // From here on the body must not change under the workers
        body.Changing = () => Interrupt(body);
        return batch;
    }

    /// <summary>Hands finished meshes to the GPU and marks their sub-chunks clean</summary>
    private void UploadBuilt(VoxelBody body, Entry entry, Batch batch, bool withinBudget)
    {
        while (!withinBudget || _uploadTicks == 0 || Stopwatch.GetElapsedTime(0, _uploadTicks).TotalMilliseconds < UploadBudgetMs)
        {
            if (!batch.Built.TryDequeue(out (int Chunk, ChunkMeshData[] Data) built)) return;

            long started = Stopwatch.GetTimestamp();
            Upload(entry, built.Chunk, built.Data);
            body.MarkChunkClean(built.Chunk);
            _uploadTicks += Math.Max(1, Stopwatch.GetTimestamp() - started);
        }
    }

    /// <summary>
    /// A body is about to change, or its look did: stops its workers and waits for them. What
    /// they built and what they had not got to is all still marked dirty, and goes again.
    /// </summary>
    private void Interrupt(VoxelBody body)
    {
        if (!_entries.TryGetValue(body, out Entry? entry) || entry.Pending is not { } batch)
        {
            body.Changing = null;
            return;
        }

        batch.Cancel.Cancel();
        batch.Work.Wait();
        batch.Built.Clear();
        Close(body, entry, batch);
    }

    private static void Close(VoxelBody body, Entry entry, Batch batch)
    {
        entry.Pending = null;
        body.Changing = null;
        batch.Cancel.Dispose();

        if (batch.Failure != null)
            Console.Error.WriteLine($"[bodies] a sub-chunk of '{body.Name}' could not be meshed and is left out: {batch.Failure}");
    }

    private void RebuildWithinBudget(VoxelBody body, Entry entry)
    {
        for (int i = 0; i < body.ChunkCount; i++)
        {
            if (!body.IsChunkDirty(i)) continue;

            // Nothing to mesh costs nothing, and so does not count against the budget
            (int x, int y, int z) = body.ChunkOrigin(i);
            if (body.IsSurfaceFree(x, y, z))
            {
                Free(entry, i);
                body.MarkChunkClean(i);
                continue;
            }

            if (!RebuildAllowed()) continue;

            _rebuildsThisFrame++;
            Rebuild(body, entry, i);
            body.MarkChunkClean(i);
        }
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

        if (entry.Pending is { } batch)
        {
            // Nobody waits for these workers: they only read the body, and their meshes are dropped
            batch.Cancel.Cancel();
            batch.Work.ContinueWith(_ => batch.Cancel.Dispose(), TaskScheduler.Default);
            body.Changing = null;
        }

        FreeAll(entry);
    }

    private Entry EntryFor(VoxelBody body)
    {
        if (_entries.TryGetValue(body, out Entry? entry)) return entry;

        var slots = new int[body.ChunkCount];
        Array.Fill(slots, -1);

        entry = new Entry { Parts = new GpuMesh[]?[body.ChunkCount], Slot = slots };
        _entries[body] = entry;

        return entry;
    }

    private void Rebuild(VoxelBody body, Entry entry, int chunkIndex)
    {
        (int originX, int originY, int originZ) = body.ChunkOrigin(chunkIndex);
        Upload(entry, chunkIndex, VoxelBodyMesher.Build(_builder, body, originX, originY, originZ, _mode == TerrainMode.Smooth));
    }

    private void Upload(Entry entry, int chunkIndex, ChunkMeshData[] data)
    {
        Free(entry, chunkIndex);

        if (data.Length == 0) return;

        var parts = new GpuMesh[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            parts[i] = new GpuMesh(data[i].Vertices.AsSpan(0, data[i].VertexCount), data[i].Indices.AsSpan(0, data[i].IndexCount));
            GpuBytes += parts[i].Bytes;
            Triangles += parts[i].TriangleCount;
        }

        entry.Parts[chunkIndex] = parts;
        entry.Slot[chunkIndex] = entry.Meshed.Count;
        entry.Meshed.Add(chunkIndex);
    }

    private void Free(Entry entry, int chunkIndex)
    {
        GpuMesh[]? parts = entry.Parts[chunkIndex];
        if (parts == null) return;

        foreach (GpuMesh part in parts)
        {
            GpuBytes -= part.Bytes;
            Triangles -= part.TriangleCount;
            part.Dispose();
        }

        entry.Parts[chunkIndex] = null;

        // Out of the list of meshed sub-chunks: the last one takes its place
        int slot = entry.Slot[chunkIndex];
        int last = entry.Meshed[^1];
        entry.Meshed[slot] = last;
        entry.Slot[last] = slot;
        entry.Meshed.RemoveAt(entry.Meshed.Count - 1);
        entry.Slot[chunkIndex] = -1;
    }

    private void FreeAll(Entry entry)
    {
        while (entry.Meshed.Count > 0)
            Free(entry, entry.Meshed[^1]);
    }

    public void Dispose()
    {
        foreach ((VoxelBody body, Entry entry) in _entries)
        {
            if (entry.Pending is { } batch)
            {
                batch.Cancel.Cancel();
                batch.Work.Wait();
                batch.Cancel.Dispose();
                body.Changing = null;
            }

            FreeAll(entry);
        }

        _entries.Clear();
    }
}
