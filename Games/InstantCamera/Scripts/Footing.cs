using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// Sets a print down on the ground that is there. A hand that holds a print straight is still
/// rarely at the height it was taken at: the player hovers on the jetpack, is in mid-jump or
/// stands on a ledge, and the street the print was to carry on then lies a block above the
/// street it meets, or below it. So a print that goes down upright looks at the floors it
/// shows along the sides of its frame, which is where it will meet the world, and at the
/// floors the world has in those places. If far more of them meet a block or two higher or
/// lower than at the height of the hand, that is where the print goes. Where nothing meets,
/// in mid-air or on broken ground, it stays where the hand has it.
///
/// A print held tilted is a ramp, and a ramp is for driving up. Tilted about the eye, the
/// street it shows begins a few metres ahead and, tipped up by a quarter of a right angle, a
/// metre over the road: a step no car gets up. So a tilted print goes up or down by whatever
/// it takes for its floor to begin on the ground that is there.
/// </summary>
internal static class Footing
{
    /// <summary>Blocks up or down a print is moved at most to stand on the ground</summary>
    public const int Reach = 2;

    /// <summary>Metres from the eye within which a print's floors are looked at: the seam near the player is the one they see</summary>
    private const float Within = 48f;

    /// <summary>Metres inside the frame's sides at which floors are looked for: far enough in to be whole blocks of the print</summary>
    private const float Inset = 0.75f;

    /// <summary>Floors that have to meet before a print is moved for them: a few that happen to line up are no ground</summary>
    private const int Least = 6;

    /// <summary>Metres up or down a tilted print is moved at most for its floor to begin on the ground</summary>
    public const float RampReach = 3f;

    /// <summary>Tilted further than this a print's floor is a wall, and is left as held</summary>
    private static readonly float SteepestRamp = MathF.Cos(50f * MathF.PI / 180f);

    /// <summary>Can one stand on it? Pieces of terrain, on the world's own spacing; not cars, which are built of far finer voxels</summary>
    public static bool IsGround(VoxelBody body) => body.VoxelScale >= 0.5f;

    /// <summary>Is there ground at a point, in any of these pieces?</summary>
    public static Func<Vector3, bool> SolidIn(IReadOnlyList<VoxelBody> pieces)
    {
        List<VoxelBody> ground = pieces.Where(IsGround).ToList();

        return point =>
        {
            foreach (VoxelBody piece in ground)
                if (piece.IsSolidAt(point)) return true;

            return false;
        };
    }

    /// <summary>Is there ground at a point, in the world or in any piece that stands in it?</summary>
    public static Func<Vector3, bool> SolidIn(VoxelWorld world, IReadOnlyList<VoxelBody> bodies)
    {
        Func<Vector3, bool> pieces = SolidIn(bodies);

        return point => world.GetSubVoxel(
            (int)MathF.Floor(point.X * SubVoxels.Divisions),
            (int)MathF.Floor(point.Y * SubVoxels.Divisions),
            (int)MathF.Floor(point.Z * SubVoxels.Divisions)) != 0 || pieces(point);
    }

    /// <summary>
    /// The floors a photograph shows just inside the four sides of its frame: the centres of
    /// blocks that are solid with nothing on them. <paramref name="solid"/> says what the
    /// photograph holds at a point, in the place it was taken.
    /// </summary>
    public static List<Vector3> RimFloors(CameraPose taken, float tanHalf, float near, float depth, Func<Vector3, bool> solid)
    {
        FrustumVolume frame = FrustumVolume.FromPose(taken, tanHalf, tanHalf, near, depth);
        var looked = new HashSet<(int, int, int)>();
        var floors = new List<Vector3>();

        for (float along = MathF.Max(near, 1f); along <= MathF.Min(depth, Within); along += 1f)
        {
            float half = along * tanHalf;
            if (half <= Inset) continue;

            for (float across = -half; across <= half; across += 1f)
            {
                Look(new Vector3(half - Inset, across, -along));
                Look(new Vector3(Inset - half, across, -along));
                Look(new Vector3(across, Inset - half, -along));
                Look(new Vector3(across, half - Inset, -along));
            }
        }

        return floors;

        void Look(Vector3 seen)
        {
            Vector3 point = taken.ToWorld(seen);
            (int x, int y, int z) = ((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y), (int)MathF.Floor(point.Z));
            if (!looked.Add((x, y, z))) return;

            var block = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            Vector3 above = block + Vector3.UnitY;

            // Both have to be in the picture: outside it, nothing being there says nothing
            if (frame.Contains(block) && frame.Contains(above) && solid(block) && !solid(above)) floors.Add(block);
        }
    }

    /// <summary>
    /// How many blocks up (or, negative, down) a print should go to stand on the ground, from
    /// the pose <paramref name="put"/> it would be put down in: the height at which far more of
    /// its <paramref name="floors"/> meet floors that are there than at the height of the hand,
    /// or 0. <paramref name="solid"/> says what the world holds at a point.
    /// </summary>
    public static int Settle(IReadOnlyList<Vector3> floors, CameraPose taken, CameraPose put, Func<Vector3, bool> solid)
    {
        (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

        // Laid on its side, what were floors are walls
        if (Vector3.Transform(Vector3.UnitY, turn).Y < 0.999f) return 0;

        Span<int> meeting = stackalloc int[2 * Reach + 1];
        Span<bool> column = stackalloc bool[2 * Reach + 2];

        foreach (Vector3 floor in floors)
        {
            Vector3 at = Vector3.Transform(floor, turn) + move;

            for (int i = 0; i < column.Length; i++)
                column[i] = solid(at + Vector3.UnitY * (i - Reach));

            for (int i = 0; i < meeting.Length; i++)
                if (column[i] && !column[i + 1])
                    meeting[i]++;
        }

        int best = Reach;
        bool alone = true;

        for (int i = 0; i < meeting.Length; i++)
        {
            if (i == best) continue;

            if (meeting[i] > meeting[best])
            {
                best = i;
                alone = true;
            }
            else if (meeting[i] == meeting[best] && best != Reach)
            {
                alone = false;
            }
        }

        if (best == Reach || !alone) return 0;
        if (meeting[best] < Least || meeting[best] < 2 * meeting[Reach]) return 0;

        return best - Reach;
    }

    /// <summary>
    /// How far up (or, negative, down) a print that is held tilted should go for the floor it
    /// shows to begin on the ground, from the pose <paramref name="put"/> it would be put down
    /// in; 0 for one that is upright, which <see cref="Settle"/> sees to, for one tilted so far
    /// that its floor is a wall, and where no ground is within <see cref="RampReach"/>.
    ///
    /// The floor begins where its plane comes out of the lower side of the frame. That line is
    /// found in the middle of the frame, from the floor nearest to the eye, and set on the
    /// ground straight above or below it.
    /// </summary>
    public static float Ramp(IReadOnlyList<Vector3> floors, CameraPose taken, CameraPose put, float tanHalf, Func<Vector3, bool> solid)
    {
        (Quaternion turn, Vector3 move) = CameraPose.Between(taken, put);

        Vector3 up = Vector3.Transform(Vector3.UnitY, turn);
        if (up.Y >= 0.999f || up.Y < SteepestRamp) return 0f;

        // The top of the floor nearest to the eye, where it comes to lie
        Vector3? nearest = null;
        float least = float.MaxValue;

        foreach (Vector3 floor in floors)
        {
            Vector3 top = Vector3.Transform(floor + Vector3.UnitY * 0.5f, turn) + move;
            float away = new Vector2(top.X - put.Position.X, top.Z - put.Position.Z).LengthSquared();
            if (away >= least) continue;

            least = away;
            nearest = top;
        }

        if (nearest is not { } onTheFloor) return 0f;

        // Down the middle of the frame's lower side, to where the floor's plane crosses it
        Vector3 along = put.Forward - put.Up * tanHalf;
        float slope = Vector3.Dot(up, along);
        if (MathF.Abs(slope) < 1e-4f) return 0f;

        float reach = Vector3.Dot(up, onTheFloor - put.Position) / slope;
        if (reach <= 0f) return 0f;

        Vector3 begins = put.Position + along * reach;

        // The ground there: from above it down to the first solid cell
        const float cell = SubVoxels.CellSize;
        if (solid(begins + Vector3.UnitY * RampReach)) return 0f;

        for (float above = RampReach - cell; above >= -RampReach; above -= cell)
        {
            if (!solid(begins + Vector3.UnitY * above)) continue;

            // The cell above this one was free: the ground's top is between the two, on the cell's upper side
            float ground = MathF.Floor((begins.Y + above) / cell + 1f) * cell;
            return ground - begins.Y;
        }

        return 0f;
    }
}
