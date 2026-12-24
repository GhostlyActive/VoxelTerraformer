using System.Diagnostics;
using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>A piece came down on something: where the middle of its underside is, how wide that is, how far it fell and how fast it was</summary>
internal readonly record struct Landing(VoxelBody Body, Vector3 At, float Width, float Fell, float Speed);

/// <summary>
/// What nothing holds any more falls. After every cut the camera makes, by a photograph that
/// takes what it shows along or by a print that is put down, the place is looked at again: the
/// blocks of the world along the cut, and the pieces that stand near it. What no longer leads
/// to the ground, through blocks or through pieces it touches, comes loose: blocks leave the
/// world as a body of their own, a part of a piece becomes a piece of its own, and a print
/// that touches nothing goes as it is. They fall straight down, turned as they are, until they
/// lie on something, and from then on are pieces like any other: to stand on, to photograph,
/// to cut again. What is smaller than a handful of blocks does not fall but crumbles, and so
/// does what is too small to be seen falling from where the player stands: a frame leaves such
/// bits by the dozen along its faces, and every one that becomes a body is drawn, felt for and
/// photographed from then on. Left to fall, they are six bodies in ten after twenty deep
/// prints, with three hundredths of a percent of all the voxels between them.
///
/// The looking is spread over frames, and a loose part is meshed before it is taken out of
/// where it stood: the tower that loses its top stands a moment longer and then lets go of it
/// without a stall and without a flicker. Taking back what the camera did last also undoes
/// what fell because of it: the parts are back where they came from.
///
/// Not everything is this class's business. Cars have their own physics, flyers their own
/// minds, and the big wheel turns on its axle: none of them holds anything up here, and none
/// of them falls from here.
/// </summary>
internal sealed class Falling
{
    /// <summary>Blocks a loose part may have and still fall: a whole tower. More than that is left standing.</summary>
    public const int MostBlocks = 2_000_000;

    /// <summary>
    /// What a frame gives the search for loose parts: this long, looked at the clock every so
    /// many blocks. A tower's top takes a few frames that way, and no frame feels it.
    /// </summary>
    private const double SearchMilliseconds = 2.0;
    private const int SearchBlocks = 250;

    /// <summary>Voxels from a cut's faces within which a piece is looked at again: it may have stood on what the cut took</summary>
    private const float Beyond = 2.5f;

    /// <summary>Voxels a loose group has to have to fall; with fewer it crumbles where it is</summary>
    public const int FewestToFall = 8;

    /// <summary>
    /// Metres from the eye for each metre a loose part has to measure, as a cube of its
    /// voxels would, to fall: a palm's crown falls up to a hundred and fifty metres away, a
    /// house up to four hundred, the top of a tower at any distance. Smaller than that for
    /// where it is, a part is a dozen pixels at most and nobody sees it fall; it crumbles.
    /// </summary>
    public const float SeenFallingWithin = 40f;

    /// <summary>
    /// Loose groups one cut lets fall at most, the largest of them; the others crumble. A
    /// print a kilometre deep can loosen hundreds of things, and every body in the world is
    /// drawn and felt for in every frame from then on: a dozen a cut is what the world takes,
    /// cut after cut.
    /// </summary>
    public const int MostToFall = 12;

    /// <summary>Crumbs a part that crumbles is shown by at most: a large one is not worth a thousand</summary>
    private const int MostCrumbs = 12;

    /// <summary>Metres from the eye up to which a part that crumbles is shown by crumbs at all</summary>
    private const float CrumbsSeenWithin = 150f;

    /// <summary>
    /// A piece of up to this many voxels that is put down is looked at all over. A larger one,
    /// the ground of a deep photograph, only where the frame cut it out of the picture: what
    /// of it hangs free has a voxel on one of the frame's faces, as it stood on something there.
    /// </summary>
    private const int AllOverUpTo = 100_000;

    /// <summary>
    /// What a frame gives to letting loose parts go, once they are meshed: taking one out of
    /// the world has its columns meshed again, and fifty at once, as under a print a kilometre
    /// deep, would stall the frame. So they come loose one after the other, which is also how
    /// it looks right.
    /// </summary>
    private const double LetGoMilliseconds = 1.5;

    /// <summary>
    /// How far ahead a falling piece looks for what it will come down on: the way it goes in
    /// this many seconds, and at least this many metres. That far it falls without looking
    /// again, unless something on its way changes. Looking all the way down at once would be
    /// a tower's height for every point of its underside in one frame; feeling for the ground
    /// at every hand's breadth of the way is most of a frame for as long as a dozen pieces
    /// are in the air.
    /// </summary>
    private const float LookAheadSeconds = 0.25f;
    private const float LeastAhead = 2f;

    /// <summary>A very large piece feels with one point to a face rather than four</summary>
    private const int FineUpTo = 24_000;

    /// <summary>Metres below a face at which what lies there counts as touched</summary>
    private const float Skin = 0.02f;

    private const float TopSpeed = 55f;

    /// <summary>Below this nothing is left to land on: a cut can reach the bottom of the world</summary>
    private const float GoneBelow = -64f;

    private sealed class Piece
    {
        public required VoxelBody Body { get; init; }

        /// <summary>The fall it is in; null while it lies still</summary>
        public Drop? Drop { get; set; }

        /// <summary>Where its voxels can be in the world while it lies still; worked out when first asked for</summary>
        public (Vector3 Min, Vector3 Max)? Reach { get; set; }

        /// <summary>What a piece coming down on it asks, for as long as it lies where it lies; made when first asked for</summary>
        public BodyFeeler? Feeler { get; set; }

        /// <summary>It was moved, turned or cut: what was worked out for where it lay is stale</summary>
        public void Moved()
        {
            Reach = null;
            Feeler = null;
        }
    }

    /// <summary>A fall: the points of the underside around the body's position, the box they fill, and how it goes</summary>
    private sealed class Drop
    {
        public required Vector3[] Feelers { get; init; }
        public required Vector3 Low { get; init; }
        public required Vector3 High { get; init; }
        public float Speed { get; set; }
        public float Fallen { get; set; }

        /// <summary>Metres it can go on falling before it has to look at what is below it again</summary>
        public float Clear { get; set; }

        /// <summary>At the end of those metres it lies on something; if not, that is only as far as it looked</summary>
        public bool Meets { get; set; }

        /// <summary>Something changed that may lie on its way down</summary>
        public void LookAgain()
        {
            Clear = 0f;
            Meets = false;
        }
    }

    /// <summary>Where to look for loose parts: places in the world where something was cut, and voxels of pieces near them</summary>
    private sealed class Check
    {
        public CellSet World { get; set; } = new();
        public Dictionary<VoxelBody, CellSet> Pieces { get; } = new();

        /// <summary>The pieces the camera cut into: what it left of one may be too little to keep</summary>
        public List<VoxelBody> Cut { get; } = new();

        /// <summary>The search, once it has begun, and what it found, once that is being made ready</summary>
        public Support? Search { get; set; }
        public Lift? Lift { get; set; }

        public bool IsEmpty => World.Count == 0 && Pieces.Count == 0;

        public CellSet Of(VoxelBody piece)
        {
            if (!Pieces.TryGetValue(piece, out CellSet? voxels)) Pieces[piece] = voxels = new CellSet();
            return voxels;
        }

        /// <summary>Everything another check was to look at is looked at here too</summary>
        public void Take(Check other)
        {
            World.UnionWith(other.World);
            foreach ((VoxelBody piece, CellSet voxels) in other.Pieces) Of(piece).UnionWith(voxels);
            Cut.AddRange(other.Cut);
        }
    }

    /// <summary>
    /// A loose part on its way out: blocks of the world with the body made of them, voxels of a
    /// piece with the body made of those, or a piece that goes whole, as it is. One that
    /// crumbles has no body made for it: it is taken out, and that is all.
    /// </summary>
    private readonly record struct Part(VoxelBody? Body, CellSet? Blocks = null, VoxelBody? From = null, CellSet? Voxels = null, bool Crumbles = false);

    /// <summary>Loose parts that wait to be let go, with the bodies that were made for them and have to be meshed first</summary>
    private sealed class Lift
    {
        public Queue<Part> Waiting { get; } = new();
        public List<VoxelBody> Made { get; } = new();
        public bool Meshed { get; set; }
    }

    /// <summary>
    /// What fell because of the last thing the camera did, so that it can be undone with it:
    /// what the world and the pieces held before parts were taken out of them, the bodies those
    /// parts became, and where the pieces stood that fell whole. Also what was still to be
    /// looked at from before, which is looked at again once this is undone.
    /// </summary>
    private sealed class Aftermath(object? cause, Check? carried)
    {
        public object? Cause { get; } = cause;
        public Check? Carried { get; } = carried;
        public List<VoxelWorld.KeptSlabs> World { get; } = new();
        public List<(VoxelBody Piece, VoxelBody.KeptParts Kept)> Parts { get; } = new();
        public List<VoxelBody> Made { get; } = new();
        public List<(VoxelBody Body, Vector3 From)> Fell { get; } = new();
        public List<VoxelBody> Crumbled { get; } = new();
    }

    private readonly IBodyHost _host;
    private readonly WorldFeeler _ground;
    private readonly Func<IReadOnlyList<VoxelBody>, bool>? _prepare;

    private readonly Dictionary<VoxelBody, Piece> _pieces = new();
    private readonly List<Piece> _inTheAir = new();
    private readonly List<Piece> _below = new();

    private Check? _check;
    private Aftermath? _last;

    /// <summary>
    /// <paramref name="prepare"/> meshes bodies that are not in the scene yet and says when it
    /// is done, the scene's own way of doing that; without it they are ready at once.
    /// </summary>
    public Falling(IBodyHost host, Func<IReadOnlyList<VoxelBody>, bool>? prepare = null)
    {
        _host = host;
        _ground = new WorldFeeler(host.World);
        _prepare = prepare;

        // Whoever cuts into the ground, puts it back or loads it: what falls over it looks again.
        // Not so when ground is let go of far from the player: what was seen there is still there.
        host.World.ChunkDirty += (chunk, _, _, _) => LookAgainOver(chunk);
    }

    /// <summary>A part came loose and starts to fall, as the body it now is</summary>
    public event Action<VoxelBody>? CameLoose;

    /// <summary>A piece came down on something and lies still</summary>
    public event Action<Landing>? Landed;

    /// <summary>A voxel of something too small to fall crumbled: where it was, what it was made of, and how large it was</summary>
    public event Action<Vector3, byte, float>? Crumbled;

    /// <summary>
    /// Where the world is looked at from, which decides what is worth letting fall; set it
    /// before every <see cref="Update"/>. With none, everything is as near as can be.
    /// </summary>
    public Vector3? Eye { get; set; }

    /// <summary>The pieces that obey gravity, lying or falling</summary>
    public int Count => _pieces.Count;

    public int InTheAir => _inTheAir.Count;

    /// <summary>Is anything still being looked at or falling?</summary>
    public bool Busy => _check != null || _inTheAir.Count > 0;

    public bool Has(VoxelBody body) => _pieces.ContainsKey(body);

    public bool IsFalling(VoxelBody body) => _pieces.TryGetValue(body, out Piece? piece) && piece.Drop != null;

    /// <summary>How a body moves if it is a piece in the air, for what stands on it or lies under it</summary>
    public Vector3 VelocityOf(VoxelBody body)
        => _pieces.TryGetValue(body, out Piece? piece) && piece.Drop is { } drop ? -Vector3.UnitY * drop.Speed : Vector3.Zero;

    // --- What the camera did ---

    /// <summary>A photograph cut out what it shows: what stood on that, or hung from it, is looked at</summary>
    public void CutOut(Photograph.Hole hole)
    {
        Check check = Begin(hole);

        TakeIn(check, hole.TakeCutThrough());
        Recut(hole.Cut, check);
        LookNear(check, hole.Volume, inside: false);
    }

    /// <summary>
    /// A print was put down. <paramref name="pieces"/> are those of its pieces that obey
    /// gravity from here on: all but the cars and the flyers among them. They are looked at, and
    /// so is what stood where the print cut its place. <paramref name="onFrame"/> says of a
    /// piece which of its voxels the photograph's frame went through, if that was noted when
    /// the photograph was taken; if not, they are looked for here.
    /// </summary>
    public void Placed(Photograph.Placement placement, IEnumerable<VoxelBody> pieces, Func<VoxelBody, CellSet?>? onFrame = null)
    {
        Check check = Begin(placement);
        FrustumVolume? frame = placement.Hole?.Volume;

        if (placement.Hole is { } hole)
        {
            TakeIn(check, hole.TakeCutThrough());
            Recut(hole.Cut, check);
            LookNear(check, hole.Volume, inside: false);
        }

        foreach (VoxelBody body in pieces)
        {
            _pieces[body] = new Piece { Body = body };

            if (!body.HoldsMoreThan(AllOverUpTo)) body.AddSolid(check.Of(body));
            else if (onFrame?.Invoke(body) is { } cut) check.Of(body).UnionWith(cut);
            else if (frame != null) LookAt(check, body, frame, beyond: 0f, inside: false);
        }
    }

    /// <summary>
    /// What the camera did last is about to be undone: before it is, everything that fell
    /// because of it goes back. The parts are in the world and in their pieces again, and the
    /// pieces that fell whole are where they stood. Call it before the print is taken back or
    /// the hole is filled.
    /// </summary>
    public void Undo(object cause)
    {
        if (_last == null || !ReferenceEquals(_last.Cause, cause)) return;

        Aftermath last = _last;
        _last = null;

        // Whatever is still being looked at was set off by what is undone now, or is older: that is looked at again
        Discard(_check?.Lift);
        _check = null;

        if (last.Carried is { IsEmpty: false } carried)
        {
            _check = new Check();
            _check.Take(carried);
        }

        for (int i = last.Fell.Count - 1; i >= 0; i--)
        {
            (VoxelBody body, Vector3 from) = last.Fell[i];
            if (!_pieces.TryGetValue(body, out Piece? piece)) continue;

            body.Position = from;
            Rest(piece);
        }

        foreach (VoxelBody body in last.Made)
        {
            Forget(body);
            _host.RemoveBody(body);
        }

        // A piece that crumbled whole is back, as it was and where it was
        foreach (VoxelBody body in last.Crumbled)
        {
            body.MarkAllDirty();
            _host.AddBody(body);
            _pieces[body] = new Piece { Body = body };
        }

        for (int i = last.Parts.Count - 1; i >= 0; i--)
        {
            (VoxelBody body, VoxelBody.KeptParts kept) = last.Parts[i];
            body.Restore(kept);

            if (_pieces.TryGetValue(body, out Piece? piece)) piece.Moved();
        }

        for (int i = last.World.Count - 1; i >= 0; i--)
            _host.World.Restore(last.World[i]);

        // Pieces are back that were gone, and whole that were not: whatever else is in the air has them below it again
        LookAgain();
    }

    /// <summary>
    /// A print was taken back: its pieces are in the hand again, and what stood where it lay is
    /// back. Whatever lay on the print in the meantime is looked at. Call it once the print has
    /// given back what it took.
    /// </summary>
    public void TakenBack(Photograph.Placement placement)
    {
        foreach (VoxelBody body in placement.Pieces) Forget(body);

        if (placement.Hole is { } hole) FilledIn(hole);
    }

    /// <summary>The hole a photograph cut was filled again: what lies in it or next to it is looked at. Call it once the hole is filled.</summary>
    public void FilledIn(Photograph.Hole hole)
    {
        Check check = Begin(null);

        Recut(hole.Cut);
        LookNear(check, hole.Volume, inside: true);
    }

    /// <summary>
    /// A body that was somebody else's business obeys gravity from here on, and is looked at,
    /// all of it, along with what the camera just did: a flyer too little is left of to fly,
    /// and its rotor, which nothing cut
    /// </summary>
    public void Take(VoxelBody body)
    {
        if (_pieces.ContainsKey(body)) return;

        _pieces[body] = new Piece { Body = body };
        body.AddSolid((_check ?? Begin(null)).Of(body));
    }

    /// <summary>A piece is somebody else's business again, wherever it is: a flyer that is whole again and flies</summary>
    public void Release(VoxelBody body) => Forget(body);

    /// <summary>
    /// A new look at the world, for something the camera did: what was still being looked at
    /// is looked at again from scratch along with it, because the world is another one now.
    /// What falls from here on is undone with <paramref name="cause"/>, if anything can undo that.
    /// </summary>
    private Check Begin(object? cause)
    {
        Check? before = _check;
        Discard(before?.Lift);

        _check = new Check();
        if (before != null) _check.Take(before);

        _last = new Aftermath(cause, before);
        LookAgain();
        return _check;
    }

    /// <summary>Bodies that were made ready for parts that will not be taken out after all: those of the parts still waiting</summary>
    private void Discard(Lift? lift)
    {
        if (lift == null) return;

        foreach (Part part in lift.Waiting)
            if (part.Body != null && (part.Blocks != null || part.From != null))
                _host.RemoveBody(part.Body);
    }

    /// <summary>
    /// Something cut into these bodies or gave them back what it had cut: what was worked out
    /// for those that are pieces is stale. After a cut, <paramref name="cutFor"/> is the check
    /// that looks at how much it left of them.
    /// </summary>
    private void Recut(IReadOnlyList<VoxelBody> bodies, Check? cutFor = null)
    {
        foreach (VoxelBody body in bodies)
        {
            if (!_pieces.TryGetValue(body, out Piece? piece)) continue;

            cutFor?.Cut.Add(body);
            piece.Moved();
            if (piece.Drop is { } drop) piece.Drop = NewDrop(body, drop.Speed, drop.Fallen);
        }
    }

    /// <summary>The blocks a cut went through are looked at; the first such set is taken as it is, not copied</summary>
    private static void TakeIn(Check check, CellSet cutThrough)
    {
        if (check.World.Count == 0) check.World = cutThrough;
        else check.World.UnionWith(cutThrough);
    }

    /// <summary>Every piece that lies still has its voxels near the faces of a volume looked at</summary>
    private void LookNear(Check check, FrustumVolume volume, bool inside)
    {
        foreach (Piece piece in _pieces.Values)
            if (piece.Drop == null)
                LookAt(check, piece.Body, volume, Beyond, inside);
    }

    /// <summary>A body's voxels near the faces of a volume are looked at</summary>
    private static void LookAt(Check check, VoxelBody body, FrustumVolume volume, float beyond, bool inside)
    {
        bool known = check.Pieces.TryGetValue(body, out CellSet? voxels);
        voxels ??= new CellSet();

        body.NearFaces(volume, beyond, voxels, inside);

        if (!known && voxels.Count > 0) check.Pieces[body] = voxels;
    }

    // --- Each frame ---

    /// <summary>One frame: the search for loose parts goes on a little, and what is in the air falls</summary>
    public void Update(float dt, float gravity)
    {
        Look();

        if (_inTheAir.Count == 0) return;

        // From the lowest up: what lands this frame is there for what comes down on it
        _below.Clear();
        _below.AddRange(_inTheAir);
        _below.Sort((a, b) => (a.Body.Position.Y + a.Drop!.Low.Y).CompareTo(b.Body.Position.Y + b.Drop!.Low.Y));

        foreach (Piece piece in _below)
            if (piece.Drop != null)
                Advance(piece, dt, gravity);
    }

    /// <summary>
    /// The search goes on for a frame's worth. Once it is through, what it found loose is made
    /// into bodies and meshed, and only then taken out of where it stood and let go.
    /// </summary>
    private void Look()
    {
        if (_check is not { } check) return;

        if (check.Lift == null)
        {
            check.Search ??= NewSearch(check);

            long started = Stopwatch.GetTimestamp();
            bool through;

            do through = check.Search.Step(SearchBlocks);
            while (!through && Stopwatch.GetElapsedTime(started).TotalMilliseconds < SearchMilliseconds);

            if (!through) return;

            check.Lift = MakeReady(check, check.Search.Loose);
        }

        if (!check.Lift.Meshed)
        {
            if (check.Lift.Made.Count > 0 && _prepare != null && !_prepare(check.Lift.Made)) return;

            check.Lift.Meshed = true;
        }

        long began = Stopwatch.GetTimestamp();

        while (check.Lift.Waiting.TryDequeue(out Part part))
        {
            LetGo(part);
            if (Stopwatch.GetElapsedTime(began).TotalMilliseconds >= LetGoMilliseconds) break;
        }

        // What lay still came loose, or lost a part: whatever was in the air before looks again at what is below it
        LookAgain();

        if (check.Lift.Waiting.Count == 0) _check = null;
    }

    private Support NewSearch(Check check)
    {
        var scene = new HashSet<VoxelBody>(_host.Bodies);
        var standing = new List<VoxelBody>();

        foreach (Piece piece in _pieces.Values)
            if (piece.Drop == null && scene.Contains(piece.Body))
                standing.Add(piece.Body);

        var search = new Support(_host.World, standing, MostBlocks);

        search.SeedWorld(check.World);
        foreach ((VoxelBody piece, CellSet voxels) in check.Pieces) search.SeedPiece(piece, voxels);

        return search;
    }

    /// <summary>
    /// Loose groups as the bodies they will fall as, and what is to crumble instead; nothing
    /// is taken out of anything yet
    /// </summary>
    private Lift MakeReady(Check check, IReadOnlyList<LooseGroup> loose)
    {
        var lift = new Lift();

        // The largest fall, of those large enough to be seen falling: past the dozen a cut is
        // allowed, what is left crumbles like the bits
        List<(LooseGroup Group, int Voxels)> bySize = loose
            .Select(group => (group, (group.World?.Count ?? 0) + group.Pieces.Values.Sum(voxels => voxels.Count)))
            .OrderByDescending(group => group.Item2)
            .ToList();

        int falling = 0;

        for (int i = 0; i < bySize.Count; i++)
        {
            LooseGroup group = bySize[i].Group;
            bool crumbles = falling >= MostToFall || bySize[i].Voxels < FewestAt(Nearest(group));

            if (!crumbles) falling++;

            if (group.World is { } blocks)
            {
                if (crumbles)
                {
                    lift.Waiting.Enqueue(new Part(null, Blocks: blocks, Crumbles: true));
                }
                else if (_host.World.CopyOut(blocks, "loose") is { } body)
                {
                    lift.Waiting.Enqueue(new Part(body, Blocks: blocks));
                    lift.Made.Add(body);
                }
            }

            foreach ((VoxelBody piece, CellSet voxels) in group.Pieces)
            {
                // All of it: the piece goes as it is
                if (!piece.HoldsMoreThan(voxels.Count))
                {
                    lift.Waiting.Enqueue(new Part(piece, Crumbles: crumbles));
                    continue;
                }

                if (crumbles)
                {
                    lift.Waiting.Enqueue(new Part(null, From: piece, Voxels: voxels, Crumbles: true));
                }
                else if (piece.CopyOut(voxels) is { } part)
                {
                    lift.Waiting.Enqueue(new Part(part, From: piece, Voxels: voxels));
                    lift.Made.Add(part);
                }
            }
        }

        // What a cut left of a piece may be a few voxels that still lie on something: they hold,
        // but they are no piece worth keeping, and go the way of the bits
        foreach (VoxelBody piece in check.Cut)
            if (!piece.IsEmpty && !piece.HoldsMoreThan(FewestToFall - 1))
                lift.Waiting.Enqueue(new Part(piece, Crumbles: true));

        return lift;
    }

    /// <summary>The voxels a loose part needs to fall, so many metres from the eye</summary>
    internal static int FewestAt(float metres)
    {
        float across = metres / SeenFallingWithin;
        return Math.Max(FewestToFall, (int)MathF.Min(across * across * across, int.MaxValue / 2));
    }

    /// <summary>How far from the eye the nearest voxel of a loose group is; of a large part, the nearest middle of the cubes it lies in</summary>
    private float Nearest(LooseGroup group)
    {
        if (Eye is not { } eye) return 0f;

        float nearest = float.MaxValue;

        if (group.World is { } blocks) nearest = Nearest(blocks, eye, at => at);
        foreach ((VoxelBody piece, CellSet voxels) in group.Pieces)
            nearest = MathF.Min(nearest, Nearest(voxels, eye, piece.ToWorld));

        return nearest;
    }

    private static float Nearest(CellSet voxels, Vector3 eye, Func<Vector3, Vector3> toWorld)
    {
        // A part of a few hundred voxels is the one the answer decides about: it is measured
        // voxel by voxel. A larger one only counts for less than it is from hundreds of metres
        // off, where the thirty that the middle of a cube can be out by decide nothing.
        const int exactUpTo = 512;
        float nearest = float.MaxValue;

        if (voxels.Count <= exactUpTo)
        {
            voxels.ForEach((x, y, z) => nearest = MathF.Min(nearest, Vector3.Distance(toWorld(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f)), eye)));
            return nearest;
        }

        const float half = CellSet.CubeSize * 0.5f;

        foreach ((int x, int y, int z) in voxels.Cubes)
        {
            Vector3 middle = toWorld(new Vector3(x * CellSet.CubeSize + half, y * CellSet.CubeSize + half, z * CellSet.CubeSize + half));
            nearest = MathF.Min(nearest, Vector3.Distance(middle, eye));
        }

        return nearest;
    }

    /// <summary>A loose part leaves where it stood, its body takes its place in the same frame, and it falls; or it crumbles</summary>
    private void LetGo(Part part)
    {
        Aftermath last = _last ??= new Aftermath(null, null);

        // A piece that goes whole, unless it is gone or on its way already
        if (part.Blocks == null && part.From == null)
        {
            if (!_pieces.TryGetValue(part.Body!, out Piece? whole) || whole.Drop != null) return;

            if (part.Crumbles)
            {
                var all = new CellSet();
                whole.Body.AddSolid(all);
                Crumble(all, whole.Body);

                Forget(whole.Body);
                _host.RemoveBody(whole.Body);
                last.Crumbled.Add(whole.Body);
                return;
            }

            last.Fell.Add((whole.Body, whole.Body.Position));
            Fall(whole);
            return;
        }

        if (part.Crumbles) Crumble(part.Blocks ?? part.Voxels!, part.From);

        if (part.Blocks != null)
        {
            last.World.Add(_host.World.Clear(part.Blocks));
        }
        else
        {
            last.Parts.Add((part.From!, part.From!.Clear(part.Voxels!)));
            if (_pieces.TryGetValue(part.From, out Piece? from)) from.Moved();
        }

        if (part.Body is not { } body) return;

        last.Made.Add(body);
        _host.AddBody(body);

        var piece = new Piece { Body = body };
        _pieces[body] = piece;
        Fall(piece);
    }

    /// <summary>
    /// Says of voxels that they crumble, while they are still there: those of a body, or
    /// blocks of the world. Of a part with many only every so many are named.
    /// </summary>
    private void Crumble(CellSet voxels, VoxelBody? of)
    {
        if (Crumbled == null) return;

        int every = Math.Max(1, voxels.Count / MostCrumbs);
        int at = 0;

        voxels.ForEach((x, y, z) =>
        {
            if (at++ % every != 0) return;

            var middle = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            Vector3 where = of?.ToWorld(middle) ?? middle;

            // Too far off to be seen falling is too far off for crumbs to be seen
            if (Eye is { } eye && Vector3.DistanceSquared(where, eye) > CrumbsSeenWithin * CrumbsSeenWithin) return;

            Crumbled(where, (byte)(of?.Get(x, y, z) ?? _host.World.GetBlock(x, y, z)), of?.VoxelScale ?? 1f);
        });
    }

    private void Fall(Piece piece)
    {
        piece.Drop = NewDrop(piece.Body, speed: 0f, fallen: 0f);
        piece.Moved();
        _inTheAir.Add(piece);

        CameLoose?.Invoke(piece.Body);
    }

    private static Drop NewDrop(VoxelBody body, float speed, float fallen)
    {
        List<Vector3> under = body.Underside(-Vector3.UnitY, fine: true);
        if (under.Count > FineUpTo) under = body.Underside(-Vector3.UnitY, fine: false);

        var feelers = new Vector3[under.Count];
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);

        for (int i = 0; i < feelers.Length; i++)
        {
            feelers[i] = body.ToWorld(under[i]) - body.Position;
            low = Vector3.Min(low, feelers[i]);
            high = Vector3.Max(high, feelers[i]);
        }

        // A body nothing is left of has no underside; it falls out of the world and is gone
        if (feelers.Length == 0) low = high = Vector3.Zero;

        return new Drop { Feelers = feelers, Low = low, High = high, Speed = speed, Fallen = fallen };
    }

    private void Rest(Piece piece)
    {
        piece.Drop = null;
        piece.Moved();
        _inTheAir.Remove(piece);
        LookAgain();
    }

    /// <summary>The body is no piece of this class's any more, wherever it is</summary>
    private void Forget(VoxelBody body)
    {
        if (!_pieces.Remove(body, out Piece? piece)) return;

        _inTheAir.Remove(piece);
        LookAgain();
    }

    /// <summary>
    /// The pieces that lie still are no longer what they were, or where: one came to rest, one
    /// came loose, one was cut or taken away. Whatever is in the air looks again at what is
    /// below it before it falls on.
    /// </summary>
    private void LookAgain()
    {
        foreach (Piece piece in _inTheAir) piece.Drop!.LookAgain();
    }

    /// <summary>The ground of a chunk is no longer what it was: what is in the air over it looks again</summary>
    private void LookAgainOver(ChunkCoord chunk)
    {
        float west = chunk.X * Chunk.Size - 1f;
        float north = chunk.Z * Chunk.Size - 1f;

        foreach (Piece piece in _inTheAir)
        {
            Drop drop = piece.Drop!;
            Vector3 low = piece.Body.Position + drop.Low;
            Vector3 high = piece.Body.Position + drop.High;

            if (high.X >= west && low.X <= west + Chunk.Size + 2f && high.Z >= north && low.Z <= north + Chunk.Size + 2f)
                drop.LookAgain();
        }
    }

    // --- Falling ---

    private readonly List<BodyFeeler> _under = new();

    private void Advance(Piece piece, float dt, float gravity)
    {
        VoxelBody body = piece.Body;
        Drop drop = piece.Drop!;

        // Of ground that is not loaded nothing is known: the piece waits for it to come back
        if (!_host.World.TryGetChunk(new ChunkCoord((int)MathF.Floor(body.Position.X / Chunk.Size), (int)MathF.Floor(body.Position.Z / Chunk.Size)), out _)) return;

        drop.Speed = MathF.Min(drop.Speed + gravity * dt, TopSpeed);

        float left = drop.Speed * dt;

        while (left > 0f)
        {
            if (drop.Clear <= 0f)
            {
                if (!drop.Meets) LookAhead(piece, MathF.Max(LeastAhead, drop.Speed * LookAheadSeconds));

                if (drop.Clear <= 0f)
                {
                    Land(piece);
                    return;
                }
            }

            float move = MathF.Min(left, drop.Clear);

            body.Position -= Vector3.UnitY * move;
            drop.Clear -= move;
            drop.Fallen += move;
            left -= move;
        }

        if (body.Position.Y + drop.High.Y < GoneBelow)
        {
            Forget(body);
            _host.RemoveBody(body);
        }
    }

    /// <summary>
    /// How far the piece can fall from where it is before any point of its underside lies on
    /// something, the ground or a piece that lies still, looked for over the next
    /// <paramref name="stretch"/> metres of the way. Each point asks once how far below it
    /// the first solid is, and no further down than the nearest one found so far.
    /// </summary>
    private void LookAhead(Piece piece, float stretch)
    {
        Drop drop = piece.Drop!;

        PickUnder(piece, stretch);
        _ground.LookAfresh();

        Vector3 from = piece.Body.Position - Vector3.UnitY * Skin;
        float nearest = float.PositiveInfinity;

        foreach (Vector3 feeler in drop.Feelers)
        {
            Vector3 point = from + feeler;
            float within = MathF.Min(nearest, stretch);
            float below = _ground.SolidBelow(point, within);

            foreach (BodyFeeler other in _under)
                below = MathF.Min(below, other.SolidBelow(point, MathF.Min(below, within)));

            if (below >= nearest) continue;

            nearest = below;
            if (nearest <= 0f) break;
        }

        drop.Meets = nearest <= stretch;
        drop.Clear = drop.Meets ? nearest : stretch;
    }

    /// <summary>The pieces lying still that a falling one can meet on the next metres of its way down</summary>
    private void PickUnder(Piece falling, float travel)
    {
        Drop drop = falling.Drop!;
        Vector3 low = falling.Body.Position + drop.Low - new Vector3(1f, travel + 1f, 1f);
        Vector3 high = falling.Body.Position + drop.High + Vector3.One;

        _under.Clear();

        foreach (Piece other in _pieces.Values)
        {
            if (other == falling || other.Drop != null) continue;

            (Vector3 min, Vector3 max) = other.Reach ??= other.Body.WorldReach();

            if (min.X <= high.X && max.X >= low.X && min.Y <= high.Y && max.Y >= low.Y && min.Z <= high.Z && max.Z >= low.Z)
                _under.Add(other.Feeler ??= new BodyFeeler(other.Body));
        }
    }

    private void Land(Piece piece)
    {
        VoxelBody body = piece.Body;
        Drop drop = piece.Drop!;

        drop.Fallen += SetSquare(body);
        Rest(piece);

        Vector3 middle = (drop.Low + drop.High) * 0.5f;
        float width = new Vector2(drop.High.X - drop.Low.X, drop.High.Z - drop.Low.Z).Length();

        Landed?.Invoke(new Landing(body, body.Position + new Vector3(middle.X, drop.Low.Y, middle.Z), width, drop.Fallen, drop.Speed));
    }

    /// <summary>
    /// A piece that stands upright on the lattice it came down with ends a hair above what it
    /// met, by the skin and the last halving. Its lattice and the cells of cut blocks are an
    /// eighth of a voxel apart, so it is set down to the next eighth: block on block, with no gap.
    /// Returns how far down that was.
    /// </summary>
    private static float SetSquare(VoxelBody body)
    {
        if (MathF.Abs(body.DirectionToWorld(Vector3.UnitY).Y) < 0.9999f) return 0f;

        float cell = SubVoxels.CellSize * body.VoxelScale;
        float corner = body.ToWorld(Vector3.Zero).Y;
        float down = corner - MathF.Floor(corner / cell + 0.01f) * cell;

        if (down <= 0f || down >= 2f * Skin) return 0f;

        body.Position -= Vector3.UnitY * down;
        return down;
    }
}
