using VoxelEngine.World;

namespace VoxelEngine.Rendering;

/// <summary>
/// Builds the mesh of one sub-chunk of a <see cref="VoxelBody"/> with the same meshers the terrain
/// uses: the sub-chunk plus a one-voxel rim of its neighbours goes into a <see cref="MeshGrid"/>,
/// together with the sub-voxel shapes that fall inside it. Hard-edged, equal faces merge into
/// rectangles; without the merging a planet a few hundred voxels across would be millions of
/// vertices. Smooth, the body gets the terrain's marching cubes.
///
/// There is no directional shade baked into the colours. On a sphere every face direction is
/// equally valid, so a baked "top is bright" would fight the sunlight the shader computes; a body
/// that asks for <see cref="VoxelBody.WorldShade"/> gets it from the shader, by the world normal,
/// and its mesh stays valid however it turns.
/// </summary>
public static class VoxelBodyMesher
{
    [ThreadStatic] private static byte[]? _grid;
    [ThreadStatic] private static Dictionary<int, byte[]>? _refinements;

    /// <summary>
    /// Vertices come out in body voxel coordinates, so every sub-chunk of a body is drawn with
    /// the same model matrix.
    /// </summary>
    public static ChunkMeshData[] Build(MeshBuilder builder, VoxelBody body, int originX, int originY, int originZ, bool smooth = false)
    {
        const int size = VoxelBody.ChunkSize;

        // Deep inside the rock, or out in the air around a piece, there is no surface to find,
        // and most sub-chunks of a large body are of that kind
        if (body.IsSurfaceFree(originX, originY, originZ)) return Array.Empty<ChunkMeshData>();

        byte[] blocks = _grid ??= new byte[MeshGrid.LengthFor(size, size)];
        var grid = new MeshGrid(blocks, size, size, 1);

        for (int y = -1; y <= size; y++)
        for (int z = -1; z <= size; z++)
            body.CopyRow(originX - 1, originY + y, originZ + z, blocks.AsSpan(grid.Index(-1, y, z), grid.Stride));

        Dictionary<int, byte[]> refinements = _refinements ??= new Dictionary<int, byte[]>();
        refinements.Clear();

        // A piece of terrain has its shaped voxels where it was cut near the eye; out of reach
        // of those, going through all of them for every sub-chunk would be most of the work
        if (body.HasShapesNear(originX, originY, originZ))
        {
            foreach ((int index, byte[] field) in body.Refinements)
            {
                (int x, int y, int z) = body.Coordinates(index);
                x -= originX;
                y -= originY;
                z -= originZ;

                if (x < -1 || x > size || y < -1 || y > size || z < -1 || z > size) continue;
                refinements[grid.Index(x, y, z)] = field;
            }
        }

        (int colorX, int colorY, int colorZ) = body.ColorOrigin;

        ChunkMeshData[] parts = smooth
            ? SmoothChunkMesher.Build(builder, in grid, refinements,
                colorX + originX, colorZ + originZ, 0, size, colorY + originY)
            : ChunkMesher.Build(builder, in grid, refinements,
                colorX + originX, colorZ + originZ, 0, size, colorY + originY, directionalShade: false);

        // The mesher works in sub-chunk coordinates; the body wants them in its own
        foreach (ChunkMeshData part in parts)
            for (int i = 0; i < part.VertexCount; i++)
            {
                part.Vertices[i].X += originX;
                part.Vertices[i].Y += originY;
                part.Vertices[i].Z += originZ;
            }

        return parts;
    }
}
