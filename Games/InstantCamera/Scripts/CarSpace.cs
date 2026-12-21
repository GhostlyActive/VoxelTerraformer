using System.Numerics;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The world and the bodies in it, as cars feel them: solid or not, point by point. Water is
/// not solid to a car, it sinks in. Each frame the bodies' places are noted once, and before a
/// car asks its hundreds of questions the ones anywhere near it are picked out, so a question
/// costs one look into the world and one into each of those few.
/// </summary>
internal sealed class CarSpace : ISolidSpace
{
    private readonly VoxelWorld _world;
    private readonly byte _sea;
    private readonly byte _pool;
    private readonly Func<VoxelBody, Vector3> _velocityOf;

    private readonly List<Place> _all = new();
    private readonly List<Place> _near = new();

    /// <summary>A body where it stands this frame, with what turns a world point into its voxel coordinates</summary>
    private readonly record struct Place(VoxelBody Body, Vector3 Position, Quaternion Inverse, float PerMetre, float Half, float Radius, bool Shaped);

    public CarSpace(VoxelWorld world, CityMaterials city, Func<VoxelBody, Vector3> velocityOf)
    {
        _world = world;
        _sea = city.Sea;
        _pool = city.Pool;
        _velocityOf = velocityOf;
    }

    /// <summary>Note where every body stands; once a frame, and again after bodies were moved by hand</summary>
    public void Refresh(IReadOnlyList<VoxelBody> bodies)
    {
        _all.Clear();
        foreach (VoxelBody body in bodies) _all.Add(PlaceOf(body));
    }

    private static Place PlaceOf(VoxelBody body) => new(body, body.Position, Quaternion.Conjugate(body.Rotation),
        1f / body.VoxelScale, body.Size * 0.5f, body.BoundingRadius, body.RefinementCount > 0);

    /// <summary>Only bodies that reach into the ball around <paramref name="centre"/> are asked from here on, and never <paramref name="self"/></summary>
    public void Focus(Vector3 centre, float radius, VoxelBody? self)
    {
        _near.Clear();

        foreach (Place place in _all)
        {
            if (ReferenceEquals(place.Body, self)) continue;

            float reach = radius + place.Radius;
            if (Vector3.DistanceSquared(place.Position, centre) <= reach * reach) _near.Add(place);
        }
    }

    public bool IsSolid(Vector3 point, out VoxelBody? body)
    {
        body = null;
        if (IsGround(point)) return true;

        foreach (Place place in _near)
        {
            Vector3 local = Vector3.Transform(point - place.Position, place.Inverse) * place.PerMetre + new Vector3(place.Half);

            int x = (int)MathF.Floor(local.X);
            int y = (int)MathF.Floor(local.Y);
            int z = (int)MathF.Floor(local.Z);

            if (place.Body.Get(x, y, z) == BlockRegistry.Air) continue;

            if (place.Shaped && place.Body.TryGetRefinement(x, y, z, out byte[] field))
            {
                int cellX = Math.Min((int)((local.X - x) * SubVoxels.Divisions), SubVoxels.LowMask);
                int cellY = Math.Min((int)((local.Y - y) * SubVoxels.Divisions), SubVoxels.LowMask);
                int cellZ = Math.Min((int)((local.Z - z) * SubVoxels.Divisions), SubVoxels.LowMask);
                if (!SubVoxels.IsSolid(field, cellX, cellY, cellZ)) continue;
            }

            body = place.Body;
            return true;
        }

        return false;
    }

    /// <summary>Solid ground of the world itself, down to the shape of a cut block; not a body, and not water</summary>
    public bool IsGround(Vector3 point)
    {
        int block = _world.GetSubVoxel(
            (int)MathF.Floor(point.X * SubVoxels.Divisions),
            (int)MathF.Floor(point.Y * SubVoxels.Divisions),
            (int)MathF.Floor(point.Z * SubVoxels.Divisions));

        return block != BlockRegistry.Air && block != _sea && block != _pool;
    }

    public bool IsWater(Vector3 point)
    {
        int block = _world.GetBlock((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y), (int)MathF.Floor(point.Z));
        return block == _sea || block == _pool;
    }

    /// <summary>Is the world there at all at this place? Outside what is loaded there is no ground to stand on.</summary>
    public bool IsLoaded(Vector3 point)
        => _world.TryGetChunk(new ChunkCoord((int)MathF.Floor(point.X / Chunk.Size), (int)MathF.Floor(point.Z / Chunk.Size)), out _);

    public Vector3 VelocityOf(VoxelBody body) => _velocityOf(body);
}
