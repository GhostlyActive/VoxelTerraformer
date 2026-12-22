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
}
