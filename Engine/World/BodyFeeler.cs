using System.Numerics;

namespace VoxelEngine.World;

/// <summary>
/// Asks a body that lies still how far below points it is, as a body does that comes down on
/// it with its whole underside: thousands of points, all against the same turn of the same
/// body, which is worked out once here and not for each of them. Good for as long as the body
/// is not moved or turned.
/// </summary>
public sealed class BodyFeeler
{
    /// <summary>
    /// From here on the body's up is the world's up but for rounding, and the way down one
    /// column of its grid: a print put down straight, a block of the world that came loose
    /// </summary>
    private const float Upright = 0.9999998f;

    private readonly VoxelBody _body;
    private readonly Quaternion _toLocal;
    private readonly Vector3 _position;
    private readonly Vector3 _centre;
    private readonly Vector3 _down;
    private readonly float _scale;
    private readonly bool _upright;

    public BodyFeeler(VoxelBody body)
    {
        _body = body;
        _toLocal = Quaternion.Conjugate(body.Rotation);
        _position = body.Position;
        _centre = body.GridCentre;
        _scale = body.VoxelScale;
        _down = Vector3.Transform(-Vector3.UnitY, _toLocal);
        _upright = _down.Y <= -Upright;
    }

    public VoxelBody Body => _body;

    /// <summary>
    /// How many metres straight down from a point of the world the first solid of the body
    /// lies, down to the cells of a cut voxel: 0 for a point in something solid of it,
    /// infinity when nothing of it lies within <paramref name="within"/> metres
    /// </summary>
    public float SolidBelow(Vector3 point, float within)
    {
        Vector3 local = Vector3.Transform(point - _position, _toLocal) / _scale + _centre;
        float reach = within / _scale;

        return (_upright ? _body.ColumnBelow(local, reach) : _body.SlantBelow(local, _down, reach)) * _scale;
    }
}
