using System.Numerics;
using Raylib_cs;

namespace VoxelEngine.MathTools;

/// <summary>
/// The pyramid a camera sees between two distances, as a solid: six planes facing inwards and
/// the eight corners. It answers how far inside a point lies, which is what cutting it out of a
/// voxel grid at sub-voxel precision needs.
/// </summary>
public sealed class FrustumVolume
{
    // xyz: inward normal, w: offset, so dot(normal, point) + w is the distance inside that plane
    private readonly Vector4[] _planes;

    /// <summary>Near face then far face, each bottom-left, bottom-right, top-right, top-left as the camera sees it</summary>
    public Vector3[] Corners { get; }

    public BoundingBox Bounds { get; }

    /// <summary>The six faces as inward normal (xyz) and offset (w), for callers that evaluate them in bulk</summary>
    internal ReadOnlySpan<Vector4> Faces => _planes;

    public CameraPose Pose { get; }

    private FrustumVolume(CameraPose pose, Vector4[] planes, Vector3[] corners)
    {
        Pose = pose;
        _planes = planes;
        Corners = corners;

        Vector3 min = corners[0];
        Vector3 max = corners[0];
        foreach (Vector3 corner in corners)
        {
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }

        Bounds = new BoundingBox(min, max);
    }

    /// <summary>
    /// The volume in front of <paramref name="pose"/> from <paramref name="near"/> to
    /// <paramref name="far"/> metres; <paramref name="tanHalfX"/> and <paramref name="tanHalfY"/>
    /// are the tangents of half the opening angle across and up.
    /// </summary>
    public static FrustumVolume FromPose(CameraPose pose, float tanHalfX, float tanHalfY, float near, float far)
    {
        // In camera space a point at depth t = -z lies inside the left face when x >= -tanHalfX * t,
        // and likewise for the other sides; the side faces all run through the eye
        Vector3[] normals =
        {
            new(1f, 0f, -tanHalfX),
            new(-1f, 0f, -tanHalfX),
            new(0f, 1f, -tanHalfY),
            new(0f, -1f, -tanHalfY),
            new(0f, 0f, -1f),
            new(0f, 0f, 1f),
        };
        float[] offsets = { 0f, 0f, 0f, 0f, -near, far };

        var planes = new Vector4[normals.Length];
        for (int i = 0; i < normals.Length; i++)
        {
            Vector3 normal = Vector3.Transform(Vector3.Normalize(normals[i]), pose.Rotation);
            planes[i] = new Vector4(normal, offsets[i] - Vector3.Dot(normal, pose.Position));
        }

        var corners = new Vector3[8];
        float[] depths = { near, far };
        for (int face = 0; face < 2; face++)
        {
            float depth = depths[face];
            float x = tanHalfX * depth;
            float y = tanHalfY * depth;

            corners[face * 4 + 0] = pose.ToWorld(new Vector3(-x, -y, -depth));
            corners[face * 4 + 1] = pose.ToWorld(new Vector3(x, -y, -depth));
            corners[face * 4 + 2] = pose.ToWorld(new Vector3(x, y, -depth));
            corners[face * 4 + 3] = pose.ToWorld(new Vector3(-x, y, -depth));
        }

        return new FrustumVolume(pose, planes, corners);
    }

    /// <summary>
    /// Metres inside the nearest face: positive inside, negative outside. Exact inside; outside it
    /// can come out smaller than the true distance past an edge or corner, never larger, so
    /// "further out than r" is still a safe test for a sphere of radius r being outside.
    /// </summary>
    public float SignedDistance(Vector3 point)
    {
        float distance = float.MaxValue;
        foreach (Vector4 plane in _planes)
            distance = MathF.Min(distance, plane.X * point.X + plane.Y * point.Y + plane.Z * point.Z + plane.W);

        return distance;
    }

    public bool Contains(Vector3 point) => SignedDistance(point) >= 0f;

    /// <summary>
    /// Share of a cell of side <paramref name="cellSize"/> centred on <paramref name="point"/>
    /// that lies inside, 0..1, running linearly across a face. As a fill factor it puts a cut
    /// exactly on the face instead of on the stair of whole cells around it.
    /// </summary>
    public float Coverage(Vector3 point, float cellSize)
        => Math.Clamp(0.5f + SignedDistance(point) / cellSize, 0f, 1f);
}
