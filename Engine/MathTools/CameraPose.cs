using System.Numerics;
using Raylib_cs;

namespace VoxelEngine.MathTools;

/// <summary>
/// Where a camera stands and which way it faces, as a rigid frame: x to the right, y up and the
/// view along -z, the way OpenGL cameras look. Two poses give the rigid motion that carries what
/// one of them saw into the other's view, which is how a photograph is put down somewhere else.
/// </summary>
public readonly record struct CameraPose(Vector3 Position, Quaternion Rotation)
{
    public Vector3 Forward => Vector3.Transform(-Vector3.UnitZ, Rotation);

    public Vector3 Up => Vector3.Transform(Vector3.UnitY, Rotation);

    public Vector3 Right => Vector3.Transform(Vector3.UnitX, Rotation);

    /// <summary>
    /// The pose of a raylib camera, turned by <paramref name="roll"/> radians around the line of
    /// sight; a positive roll turns the frame counter-clockwise as the viewer sees it.
    /// </summary>
    public static CameraPose FromCamera(Camera3D camera, float roll = 0f)
        => FromLook(camera.Position, camera.Target - camera.Position, camera.Up, roll);

    /// <inheritdoc cref="FromCamera"/>
    public static CameraPose FromLook(Vector3 position, Vector3 forward, Vector3 upHint, float roll = 0f)
    {
        forward = Vector3.Normalize(forward);

        Vector3 right = Vector3.Cross(forward, upHint);
        if (right.LengthSquared() < 1e-8f) right = Vector3.Cross(forward, Vector3.UnitZ); // looking straight along the hint
        right = Vector3.Normalize(right);
        Vector3 up = Vector3.Cross(right, forward);

        // System.Numerics transforms row vectors, so the rows are where the local axes end up
        var basis = new Matrix4x4(
            right.X, right.Y, right.Z, 0f,
            up.X, up.Y, up.Z, 0f,
            -forward.X, -forward.Y, -forward.Z, 0f,
            0f, 0f, 0f, 1f);

        Quaternion rotation = Quaternion.CreateFromRotationMatrix(basis);
        if (roll != 0f) rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);

        return new CameraPose(position, Quaternion.Normalize(rotation));
    }

    /// <summary>A point in camera space (x right, y up, -z ahead) out into the world</summary>
    public Vector3 ToWorld(Vector3 local) => Position + Vector3.Transform(local, Rotation);

    /// <summary>A world point in camera space</summary>
    public Vector3 ToLocal(Vector3 world) => Vector3.Transform(world - Position, Quaternion.Conjugate(Rotation));

    /// <summary>
    /// The rigid motion that shows <paramref name="to"/> exactly what <paramref name="from"/> saw:
    /// a point p ends up at Rotation * p + Translation.
    /// </summary>
    public static (Quaternion Rotation, Vector3 Translation) Between(CameraPose from, CameraPose to)
    {
        Quaternion rotation = Quaternion.Normalize(to.Rotation * Quaternion.Conjugate(from.Rotation));
        return (rotation, to.Position - Vector3.Transform(from.Position, rotation));
    }
}
