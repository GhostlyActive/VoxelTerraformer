using System.Numerics;
using VoxelEngine.MathTools;

namespace Games.InstantCamera;

/// <summary>How a print held up to be put down was straightened</summary>
internal enum Snap : byte
{
    /// <summary>Not at all: it goes down exactly as it is held</summary>
    Free,

    /// <summary>Upright, at whatever angle it is turned to, on the height of whole blocks</summary>
    Level,

    /// <summary>Along the grid: what it shows lands block on block</summary>
    Square,
}

/// <summary>
/// Straightens a print that is held almost straight. A photograph goes down by the motion from
/// the pose it was taken in to the pose it is held in, and a hand is never exact: a street held
/// two degrees off level comes down as a ramp, and half a block too high as a step. So where
/// the motion is nearly one that keeps blocks on the grid, a turn by right angles and a move
/// by whole blocks, it becomes exactly that. The piece then lies block on block, flush with
/// what it meets and without a seam. Held merely level, at some angle of its own, it is still
/// stood upright and set on the height of whole blocks. Held anything but straight, it is left
/// alone: putting things down askew is half the fun.
/// </summary>
internal static class PrintSnap
{
    /// <summary>Radians the motion may be off the grid's directions, or off level, and still be straightened</summary>
    public const float Within = 12f * MathF.PI / 180f;

    /// <summary>
    /// The pose to put a print down in that was taken in <paramref name="taken"/> and is held in
    /// <paramref name="held"/>: straightened where it is nearly straight, else as held.
    /// </summary>
    public static CameraPose Apply(CameraPose taken, CameraPose held, out Snap snap)
    {
        // The turn the pieces make from where they stood to where they are put
        Quaternion turn = Quaternion.Normalize(held.Rotation * Quaternion.Conjugate(taken.Rotation));

        Quaternion square = NearestSquare(turn);
        if (Angle(turn, square) <= Within)
        {
            // p goes to square * p + move; with the move in whole blocks the grid lands on the grid
            Vector3 turned = Vector3.Transform(taken.Position, square);
            Vector3 move = held.Position - turned;
            move = new Vector3(MathF.Round(move.X), MathF.Round(move.Y), MathF.Round(move.Z));

            snap = Snap.Square;
            return new CameraPose(turned + move, Quaternion.Normalize(square * taken.Rotation));
        }

        if (Vector3.Transform(Vector3.UnitY, turn).Y >= MathF.Cos(Within))
        {
            // What is left of the turn with the tilt taken out: the part about the vertical
            var upright = new Quaternion(0f, turn.Y, 0f, turn.W);
            upright = upright.LengthSquared() > 1e-8f ? Quaternion.Normalize(upright) : Quaternion.Identity;

            float rise = MathF.Round(held.Position.Y - taken.Position.Y);

            snap = Snap.Level;
            return new CameraPose(held.Position with { Y = taken.Position.Y + rise }, Quaternion.Normalize(upright * taken.Rotation));
        }

        snap = Snap.Free;
        return held;
    }

    /// <summary>
    /// The grid's three axes as a viewer sees them: the one nearest to their right, of the other
    /// two the one nearest to their up, and the third pointing away from them. Whichever way
    /// they look, these are three different axes, so that a print can be moved block by block
    /// in every direction.
    /// </summary>
    public static (Vector3 Right, Vector3 Up, Vector3 Away) AxesSeenBy(CameraPose viewer)
    {
        int right = Largest(viewer.Right, not: -1);
        int up = Largest(viewer.Up, not: right);
        int away = 3 - right - up;

        return (Unit(right, viewer.Right), Unit(up, viewer.Up), Unit(away, viewer.Forward));

        static int Largest(Vector3 direction, int not)
        {
            int best = -1;
            for (int axis = 0; axis < 3; axis++)
            {
                if (axis == not) continue;
                if (best < 0 || MathF.Abs(direction[axis]) > MathF.Abs(direction[best])) best = axis;
            }

            return best;
        }

        static Vector3 Unit(int axis, Vector3 along)
        {
            Vector3 unit = Vector3.Zero;
            unit[axis] = along[axis] < 0f ? -1f : 1f;
            return unit;
        }
    }

    /// <summary>The turn by right angles nearest to a turn: the one that takes each axis to the axis it ends up closest to</summary>
    private static Quaternion NearestSquare(Quaternion turn)
    {
        Vector3 up = Axis(Vector3.Transform(Vector3.UnitY, turn), Vector3.Zero);
        Vector3 right = Axis(Vector3.Transform(Vector3.UnitX, turn), up);
        Vector3 back = Vector3.Cross(right, up);

        // System.Numerics transforms row vectors, so the rows are where the axes end up
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            right.X, right.Y, right.Z, 0f,
            up.X, up.Y, up.Z, 0f,
            back.X, back.Y, back.Z, 0f,
            0f, 0f, 0f, 1f)));
    }

    /// <summary>The axis a direction is closest to, among those at right angles to <paramref name="taken"/></summary>
    private static Vector3 Axis(Vector3 direction, Vector3 taken)
    {
        direction -= taken * Vector3.Dot(direction, taken);
        Vector3 size = Vector3.Abs(direction);

        if (size.X >= size.Y && size.X >= size.Z) return new Vector3(MathF.Sign(direction.X), 0f, 0f);
        return size.Y >= size.Z ? new Vector3(0f, MathF.Sign(direction.Y), 0f) : new Vector3(0f, 0f, MathF.Sign(direction.Z));
    }

    /// <summary>Radians between two turns</summary>
    private static float Angle(Quaternion a, Quaternion b)
    {
        Quaternion between = a * Quaternion.Conjugate(b);
        return 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(between.W)));
    }
}
