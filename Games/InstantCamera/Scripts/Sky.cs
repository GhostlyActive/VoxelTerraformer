using System.Numerics;
using System.Runtime.CompilerServices;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>What became of a flyer in a photograph when the photograph was put down</summary>
internal enum Flight : byte
{
    /// <summary>The picture shows too little of it: it is a piece like any other, and lies where it was put or falls from there</summary>
    TooLittle,

    /// <summary>It would fly, but where it was put it can go neither on nor up: it waits until it can</summary>
    NoRoom,

    FliesOn,
}

/// <summary>
/// What flies over the city: an airship on its slow round of downtown, a helicopter over the
/// towers and one along the beach, gulls about the end of the pier, and every couple of
/// minutes an airliner climbing out over the sea. Each is a voxel body on a path of its own,
/// so the camera takes them like anything else, and what it takes flies on: a photograph that
/// shows enough of a flyer puts it down flying, on the path its original was on, turned and
/// moved the way the picture was. Out of the sky it was made for, it climbs over what is in
/// its way.
/// </summary>
internal sealed class Sky
{
    public const int Gulls = 8;

    /// <summary>
    /// Of a flyer, the share a photograph has to show for what it shows to fly; of a
    /// helicopter, of its rotor too. What is left of a flyer that was cut into flies by the
    /// same rule.
    /// </summary>
    public const float Enough = 0.75f;

    /// <summary>Seconds in which a flyer that was put down askew comes level</summary>
    public const float RightingSeconds = 1.5f;

    /// <summary>Something on a path: where it is and which way it flies, for a time in seconds</summary>
    private delegate (Vector3 At, Vector3 Towards) Path(float time);

    /// <summary>What every flyer of a make has in common: the one that was built, and each one a photograph put down</summary>
    private sealed record Make(string Name, int Whole)
    {
        /// <summary>The voxels of its rotor, and where the rotor sits: metres ahead of the body's middle and above it</summary>
        public int RotorWhole { get; init; }
        public Vector2 RotorMount { get; init; }

        /// <summary>How far it rolls from side to side as it flies, in radians</summary>
        public float Sway { get; init; }

        /// <summary>Half its length and half its width, and how far it reaches under and over its middle: the room it needs</summary>
        public float HalfLong { get; init; }
        public float HalfWide { get; init; }
        public float Below { get; init; }
        public float Above { get; init; }

        /// <summary>Metres a second it climbs over what is in its way</summary>
        public float Climb { get; init; }
    }

    private sealed class Flyer
    {
        public required VoxelBody Body { get; init; }
        public required Make Make { get; init; }
        public required Path Path { get; init; }
        public VoxelBody? Rotor { get; init; }

        /// <summary>Rolls from side to side a second</summary>
        public float SwayRate { get; init; }

        /// <summary>Metres a second it makes on its path</summary>
        public float Speed { get; init; }

        /// <summary>
        /// One that a photograph put down. It flies the path of its original, turned by
        /// <see cref="Turn"/> about the point <see cref="Origin"/> of that path, which now
        /// lies at <see cref="Anchor"/>; and it looks where it flies, which its original,
        /// on a path laid clear of everything, has no need to.
        /// </summary>
        public bool PutDown { get; init; }
        public Quaternion Turn { get; init; } = Quaternion.Identity;
        public Vector3 Origin { get; init; }
        public Vector3 Anchor { get; init; }

        /// <summary>How it lay when it was put down, and how far it has come level since, 0 to 1</summary>
        public Quaternion PutAs { get; init; } = Quaternion.Identity;
        public float Righted { get; set; } = 1f;

        /// <summary>Its own time on its path: it runs slow while something is in the way, and stands when it is too close</summary>
        public float Clock { get; set; }

        /// <summary>Metres it has climbed over what was in its way</summary>
        public float Lift { get; set; }

        /// <summary>Enough of it is there to fly. What is not aloft the sky moves no more: it is among the <see cref="Grounded"/>.</summary>
        public bool Aloft { get; set; } = true;
    }

    /// <summary>What a photograph's copy of a flyer's body remembers: whose it was, body or rotor, and when on its path</summary>
    private sealed record Shot(Flyer Of, bool Rotor, float Clock);

    private const float RotorTurn = 19f;

    private const float AirshipRound = 270f;
    private const float AirshipHeight = 178f;
    private const float HelicopterRound = 200f;
    private const float HelicopterHeight = 165f;

    /// <summary>A flyer looks this many seconds of flight ahead, and not less than a few metres</summary>
    private const float LookSeconds = 1.2f;
    private const float LookAtLeast = 6f;

    private readonly IBodyHost _host;
    private readonly List<Flyer> _flyers = new();
    private readonly Dictionary<VoxelBody, (Flyer Flyer, bool Rotor)> _byBody = new();
    private readonly ConditionalWeakTable<VoxelBody, Shot> _shots = new();
    private readonly List<VoxelBody> _inTheWay = new();
    private float _time;

    /// <summary>Everything that flies, for whoever wants to count it or look at it</summary>
    public IEnumerable<VoxelBody> Bodies => _flyers.Select(flyer => flyer.Body);

    public VoxelBody Airship => _flyers[0].Body;

    /// <summary>Is this body a flyer's, or a flyer's rotor? Then where it is in the air is the sky's business.</summary>
    public bool Flies(VoxelBody body) => _byBody.ContainsKey(body);

    /// <summary>
    /// The bodies and rotors of the flyers too little is left of to fly: the sky no longer moves
    /// them, and what becomes of them is up to whoever lets things fall
    /// </summary>
    public IEnumerable<VoxelBody> Grounded => BodiesOf(aloft: false);

    /// <summary>The bodies and rotors of the flyers that fly</summary>
    public IEnumerable<VoxelBody> Aloft => BodiesOf(aloft: true);

    private IEnumerable<VoxelBody> BodiesOf(bool aloft)
    {
        foreach (Flyer flyer in _flyers)
        {
            if (flyer.Aloft != aloft) continue;

            yield return flyer.Body;
            if (flyer.Rotor != null) yield return flyer.Rotor;
        }
    }

    public Sky(IBodyHost host, CityMaterials materials, Vector3 pierHead, Random random)
    {
        _host = host;
        Vector2 downtown = CityTerrain.Downtown;

        // Both go round the middle of downtown, where the towers are tallest, over the lower roofs about it
        VoxelBody airship = BuildAirship(materials);
        Add(airship, null, Round(downtown, AirshipRound, AirshipRound, AirshipHeight, 9f, 0.4f), 0f,
            new Make("airship", airship.CountSolid()) { HalfLong = 28f, HalfWide = 7.5f, Below = 7f, Above = 11.5f, Climb = 4f });

        // Out along the sand and back over the water, over the pier and short of the harbour's cranes
        int shore = CityTerrain.SouthShore(0);
        Path overTown = Round(downtown, HelicopterRound, HelicopterRound, HelicopterHeight, -24f, 2.1f);
        Path alongTheBeach = Round(new Vector2(0f, shore - 10f), 600f, 55f, 68f, 30f, 0.9f);

        foreach ((Path path, byte paint, byte trim) in new[] { (overTown, materials.SignWhite, materials.Awnings[2]), (alongTheBeach, materials.Awnings[0], materials.SignWhite) })
        {
            VoxelBody helicopter = BuildHelicopter(materials, paint, trim);
            VoxelBody rotor = BuildRotor(materials);

            // As wide as its rotor turns
            Add(helicopter, rotor, path, 0f, new Make("helicopter", helicopter.CountSolid())
            {
                RotorWhole = rotor.CountSolid(),
                RotorMount = new Vector2(1.2f, 2.5f),
                HalfLong = 5f, HalfWide = 6f, Below = 2.4f, Above = 3f, Climb = 8f,
            });
        }

        VoxelBody gull = BuildGull(materials);
        var gullMake = new Make("gull", gull.CountSolid()) { Sway = 0.25f, HalfLong = 0.5f, HalfWide = 0.8f, Below = 0.3f, Above = 0.3f, Climb = 5f };

        for (int i = 0; i < Gulls; i++)
        {
            float radius = 14f + random.NextSingle() * 34f;
            float height = pierHead.Y - 8f + random.NextSingle() * 22f;
            float speed = (7f + random.NextSingle() * 4f) * (random.Next(2) == 0 ? 1f : -1f);
            Vector2 about = new Vector2(pierHead.X, pierHead.Z) + new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 30f;

            Add(i == 0 ? gull : BuildGull(materials), null, Round(about, radius, radius * 0.8f, height, speed, random.NextSingle() * MathF.Tau),
                0.25f + random.NextSingle() * 0.2f, gullMake);
        }

        VoxelBody airliner = BuildAirliner(materials);
        Add(airliner, null, Climb(new Vector3(-2000f, 110f, 1400f), new Vector3(2000f, 320f, 900f), 78f, 140f), 0f,
            new Make("airliner", airliner.CountSolid()) { HalfLong = 28f, HalfWide = 26f, Below = 5f, Above = 11f, Climb = 15f });

        Update(0f);
    }

    /// <summary>One of the flyers the sky starts with, on the path that was laid for it</summary>
    private void Add(VoxelBody body, VoxelBody? rotor, Path path, float swayRate, Make make)
    {
        Take(new Flyer { Body = body, Rotor = rotor, Make = make, Path = path, SwayRate = swayRate, Speed = SpeedOn(path, 0f) });

        _host.AddBody(body);
        if (rotor != null) _host.AddBody(rotor);
    }

    private void Take(Flyer flyer)
    {
        _flyers.Add(flyer);
        _byBody[flyer.Body] = (flyer, false);
        if (flyer.Rotor != null) _byBody[flyer.Rotor] = (flyer, true);
    }

    private static float SpeedOn(Path path, float clock) => Vector3.Distance(path(clock).At, path(clock + 0.25f).At) / 0.25f;

    public void Update(float dt)
    {
        _time += dt;

        foreach (Flyer flyer in _flyers)
        {
            if (!flyer.Aloft) continue;

            if (flyer.PutDown) LookAhead(flyer, dt);
            else flyer.Clock += dt;

            (Vector3 at, Vector3 towards) = Where(flyer);
            Pose(flyer, at, towards);
        }
    }

    /// <summary>Where a flyer is on its path right now, and which way the path runs there</summary>
    private static (Vector3 At, Vector3 Towards) Where(Flyer flyer)
    {
        (Vector3 at, Vector3 towards) = flyer.Path(flyer.Clock);

        return (flyer.Anchor + Vector3.Transform(at - flyer.Origin, flyer.Turn) + Vector3.UnitY * flyer.Lift, Vector3.Transform(towards, flyer.Turn));
    }

    /// <summary>Puts the body where the flyer is, nose along its path, and its rotor on its mast</summary>
    private void Pose(Flyer flyer, Vector3 at, Vector3 towards)
    {
        // A body's own forward is its +X
        Quaternion heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-towards.Z, towards.X));
        float roll = flyer.Make.Sway * MathF.Sin(_time * flyer.SwayRate * MathF.Tau + flyer.SwayRate * 40f);
        Quaternion level = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(towards, roll) * heading);

        float righted = flyer.Righted * flyer.Righted * (3f - 2f * flyer.Righted);
        Quaternion lies = flyer.Righted >= 1f ? level : Quaternion.Normalize(Quaternion.Slerp(flyer.PutAs, level, righted));

        flyer.Body.Position = at;
        flyer.Body.Orientation = lies;

        if (flyer.Rotor is not { } rotor) return;

        rotor.Position = at + Vector3.Transform(new Vector3(flyer.Make.RotorMount.X, flyer.Make.RotorMount.Y, 0f), lies);
        rotor.Orientation = lies;
        rotor.Spin = _time * RotorTurn % MathF.Tau;
    }

    /// <summary>
    /// A flyer a photograph put down goes on only as fast as the way ahead is free. With
    /// something in the way it climbs, if there is room over it, and while it climbs it comes
    /// no nearer than half as far as it looks: it rises out of a street rather than nosing up
    /// to the wall across it, where a roof would be over its nose. With no room to climb it
    /// goes on slower and slower, and stops in front of what is in its way.
    /// </summary>
    private void LookAhead(Flyer flyer, float dt)
    {
        (Vector3 at, Vector3 towards) = Where(flyer);
        float free = FreeAhead(flyer, at, towards);
        bool climbs = free < 1f && FreeOverhead(flyer, at, towards);

        if (climbs) flyer.Lift += flyer.Make.Climb * dt;

        flyer.Clock += dt * (climbs ? MathF.Max(0f, free * 2f - 1f) : free);
        flyer.Righted = MathF.Min(1f, flyer.Righted + dt / RightingSeconds);
    }

    /// <summary>
    /// How much of the way a flyer looks ahead is free: 1 for all of it, 0 if something is
    /// right in front of its nose. It looks at a slice of air every metre, so that a wall one
    /// block thick is not between two looks.
    /// </summary>
    private float FreeAhead(Flyer flyer, Vector3 at, Vector3 towards)
    {
        Make make = flyer.Make;
        float look = MathF.Max(LookAtLeast, flyer.Speed * LookSeconds);
        var side = new Vector3(-towards.Z, 0f, towards.X);

        Gather(flyer, at, make.HalfLong + 1f + look + make.HalfWide);

        int slices = (int)MathF.Ceiling(look);
        for (int slice = 0; slice <= slices; slice++)
        {
            float ahead = look * slice / slices;
            if (Taken(at + towards * (make.HalfLong + 1f + ahead), side, make)) return ahead / look;
        }

        return 1f;
    }

    /// <summary>
    /// Is there room to climb? Nothing over its middle, and nothing over it most of the way
    /// out to its nose, its tail and its sides: its very ends are thin, and one that lies
    /// between two houses with the tip of its nose over a roof gets out all the same.
    /// </summary>
    private bool FreeOverhead(Flyer flyer, Vector3 at, Vector3 towards)
    {
        const float mostOfTheWay = 0.8f;

        Make make = flyer.Make;
        var side = new Vector3(-towards.Z, 0f, towards.X);
        Vector3 over = at + Vector3.UnitY * (make.Above + 1.5f);

        Gather(flyer, at, make.HalfLong + make.HalfWide + make.Above);

        for (int part = -1; part <= 1; part++)
        {
            if (Solid(over + towards * (part * make.HalfLong * mostOfTheWay))) return false;
            if (Solid(over + side * (part * make.HalfWide * mostOfTheWay))) return false;
        }

        return true;
    }

    /// <summary>Does anything stand in the upright slice of air a flyer of this make fills, across its path at a point?</summary>
    private bool Taken(Vector3 middle, Vector3 side, Make make)
    {
        // Probes no further apart than a house is wide
        int across = Math.Max(1, (int)MathF.Ceiling(make.HalfWide / 8f));
        int high = Math.Max(1, (int)MathF.Ceiling((make.Below + make.Above) / 6f));

        for (int i = -across; i <= across; i++)
        for (int j = 0; j <= high; j++)
            if (Solid(middle + side * (make.HalfWide * i / across) + Vector3.UnitY * (-make.Below + (make.Below + make.Above) * j / high))) return true;

        return false;
    }

    /// <summary>
    /// The bodies near enough to a flyer to be in its way. Whatever flies is left out, itself
    /// included: gulls fly through each other. A flyer that flies no more is in the way like
    /// any other piece.
    /// </summary>
    private void Gather(Flyer flyer, Vector3 at, float reach)
    {
        _inTheWay.Clear();

        foreach (VoxelBody body in _host.Bodies)
        {
            if (_byBody.TryGetValue(body, out (Flyer Flyer, bool Rotor) of) && of.Flyer.Aloft) continue;

            float near = reach + body.BoundingRadius;
            if (Vector3.DistanceSquared(body.Position, at) <= near * near) _inTheWay.Add(body);
        }
    }

    private bool Solid(Vector3 point)
    {
        if (BlockRegistry.IsSolid(_host.World.GetBlock((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y), (int)MathF.Floor(point.Z)))) return true;

        foreach (VoxelBody body in _inTheWay)
            if (body.IsSolidAt(point)) return true;

        return false;
    }

    // --- Photographs ---

    /// <summary>A photograph copied a body: if it is a flyer's, or a flyer's rotor, the copy remembers whose and when</summary>
    public void Photographed(VoxelBody source, VoxelBody copy)
    {
        if (_byBody.TryGetValue(source, out (Flyer Flyer, bool Rotor) of)) _shots.AddOrUpdate(copy, new Shot(of.Flyer, of.Rotor, of.Flyer.Clock));
    }

    /// <summary>
    /// A photograph was put down. Each flyer in it that the picture shows enough of flies on
    /// from where it now is, the way it now points; the others stay where they were put, like
    /// any other piece. Says for each what became of it. Flyers the photograph cut into where
    /// it went down are what is left of them from here on.
    /// </summary>
    public IReadOnlyList<(string Name, Flight Flight)> Placed(Photograph.Placement placement)
    {
        Recount(placement.Cut);

        var put = new List<(string Name, Flight Flight)>();

        foreach (VoxelBody piece in placement.Pieces)
        {
            if (!_shots.TryGetValue(piece, out Shot? shot) || shot.Rotor) continue;

            Flyer of = shot.Of;
            Make make = of.Make;
            VoxelBody? rotor = make.RotorWhole == 0 ? null : placement.Pieces.FirstOrDefault(other => _shots.TryGetValue(other, out Shot? its) && its.Rotor && its.Of == of);

            if (!EnoughOf(piece, make.Whole) || (make.RotorWhole > 0 && (rotor == null || !EnoughOf(rotor, make.RotorWhole))))
            {
                put.Add((make.Name, Flight.TooLittle));
                continue;
            }

            // The way its original was heading when the picture was taken, and the way the picture now has it
            // point: the path is turned by what lies between them, and stays level however the print was held
            (Vector3 origin, Vector3 heading) = of.Path(shot.Clock);
            Vector3 was = Vector3.Transform(heading, of.Turn);
            Vector3 nose = piece.DirectionToWorld(Vector3.UnitX) with { Y = 0f };
            Vector3 now = nose.LengthSquared() > 0.01f ? Vector3.Normalize(nose) : was;
            float turned = MathF.Atan2(Vector3.Cross(was, now).Y, Vector3.Dot(was, now));

            var flyer = new Flyer
            {
                Body = piece,
                Rotor = rotor,
                Make = make,
                Path = of.Path,
                SwayRate = of.SwayRate,
                Speed = of.Speed,
                PutDown = true,
                Turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, turned) * of.Turn),
                Origin = origin,
                Anchor = piece.Position,
                PutAs = piece.Orientation,
                Righted = 0f,
                Clock = shot.Clock,
            };

            Take(flyer);

            (Vector3 at, Vector3 towards) = Where(flyer);
            bool room = FreeAhead(flyer, at, towards) > 0f || FreeOverhead(flyer, at, towards);
            put.Add((make.Name, room ? Flight.FliesOn : Flight.NoRoom));
        }

        return put;
    }

    /// <summary>
    /// A photograph was taken back: the flyers it had put down are in the picture again, and
    /// those it had cut into are whole. Call it once the photograph has given the bodies back
    /// what it took.
    /// </summary>
    public void TakenBack(Photograph.Placement placement)
    {
        foreach (VoxelBody piece in placement.Pieces)
        {
            if (!_byBody.TryGetValue(piece, out (Flyer Flyer, bool Rotor) of) || !of.Flyer.PutDown) continue;

            _flyers.Remove(of.Flyer);
            _byBody.Remove(of.Flyer.Body);
            if (of.Flyer.Rotor != null) _byBody.Remove(of.Flyer.Rotor);
        }

        Recount(placement.Cut);
    }

    /// <summary>A photograph cut out what it shows: a flyer it left too little of flies no more, and is among the <see cref="Grounded"/></summary>
    public void CutOut(Photograph.Hole hole) => Recount(hole.Cut);

    /// <summary>The hole a photograph cut out was filled again: what is whole again flies again. Call it once the hole has given back what it took.</summary>
    public void FilledIn(Photograph.Hole hole) => Recount(hole.Cut);

    /// <summary>Something cut into these bodies, or gave back what it had cut: those that are flyers' are looked at again</summary>
    private void Recount(IReadOnlyList<VoxelBody> bodies)
    {
        foreach (VoxelBody body in bodies)
        {
            if (!_byBody.TryGetValue(body, out (Flyer Flyer, bool Rotor) of)) continue;

            Flyer flyer = of.Flyer;
            flyer.Aloft = EnoughOf(flyer.Body, flyer.Make.Whole) && (flyer.Rotor == null || EnoughOf(flyer.Rotor, flyer.Make.RotorWhole));
        }
    }

    private static bool EnoughOf(VoxelBody body, int whole) => body.CountSolid() >= whole * Enough;

    /// <summary>Round and round an oval at one height; a negative speed goes the other way</summary>
    private static Path Round(Vector2 about, float alongX, float alongZ, float height, float speed, float phase) => time =>
    {
        float angle = phase + time * speed / MathF.Max(alongX, alongZ);
        var at = new Vector3(about.X + MathF.Cos(angle) * alongX, height, about.Y + MathF.Sin(angle) * alongZ);
        var towards = Vector3.Normalize(new Vector3(-MathF.Sin(angle) * alongX, 0f, MathF.Cos(angle) * alongZ)) * MathF.Sign(speed);

        return (at, towards);
    };

    /// <summary>From one place straight to another, again and again; in between it is nowhere to be seen</summary>
    private static Path Climb(Vector3 from, Vector3 to, float speed, float every) => time =>
    {
        float flown = time % every * speed;
        float whole = Vector3.Distance(from, to);
        Vector3 towards = Vector3.Normalize((to - from) with { Y = 0f });

        // Waiting for its next turn far under the world, where no camera reaches
        return flown <= whole ? (Vector3.Lerp(from, to, flown / whole), towards) : (new Vector3(from.X, -4000f, from.Z), towards);
    };

    /// <summary>An airship: a white hull with the city's name down both sides, four red fins at the tail, a gondola under its belly</summary>
    private static VoxelBody BuildAirship(CityMaterials materials)
    {
        const int size = 2 * VoxelBody.ChunkSize;
        const float halfLong = 28f;
        const float halfThick = 7.5f;
        const string name = "VOXEL";

        var airship = new VoxelBody("airship", size, 1f) { WorldShade = true };
        int nameLong = name.Length * (BlockFont.Width + 1) - 1;

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - (size / 2 + 4);
            float across = z + 0.5f - size / 2;

            float hull = Ellipsoid(along, up, across, halfLong, halfThick, halfThick);
            if (hull <= 1f)
            {
                // A shell: what a photograph cuts open is as hollow as the real thing
                if (Ellipsoid(along, up, across, halfLong - 1.2f, halfThick - 1.2f, halfThick - 1.2f) <= 1f) continue;

                // The name reads from the bow on one side and from the stern on the other, so both read forwards
                int column = (int)MathF.Floor(across > 0f ? along + nameLong * 0.5f : nameLong * 0.5f - along);
                int row = (int)MathF.Floor(3.5f - up);
                bool letter = column >= 0 && column < nameLong && MathF.Abs(across) > 3f &&
                              BlockFont.Dot(name[column / (BlockFont.Width + 1)], column % (BlockFont.Width + 1), row);

                airship.Set(x, y, z, letter || along > halfLong - 5f ? materials.Awnings[2] : materials.SignWhite);
                continue;
            }

            // The fins: upright and level, growing towards the tail
            float fin = (-(halfLong - 11f) - along) / 11f;
            if (fin is > 0f and <= 1f)
            {
                float reach = 3.5f + 6.5f * fin;
                bool upright = MathF.Abs(across) < 0.6f && MathF.Abs(up) < reach;
                bool level = MathF.Abs(up) < 0.6f && MathF.Abs(across) < reach;
                if (upright || level) airship.Set(x, y, z, materials.Awnings[0]);
                continue;
            }

            bool gondola = MathF.Abs(along) < 6f && MathF.Abs(across) < 2f && up < -halfThick + 0.5f && up > -halfThick - 3f;
            if (!gondola) continue;

            bool glass = up > -halfThick - 2f && up < -halfThick - 1f;
            bool lamp = up < -halfThick - 2f && MathF.Abs(along) > 5f;
            airship.Set(x, y, z, lamp ? materials.Lamp : glass ? materials.Window : materials.Steel);
        }

        return airship;
    }

    /// <summary>A helicopter without its rotor: a cabin with a glass nose, a tail boom with a fin, two skids, a lamp under the belly</summary>
    private static VoxelBody BuildHelicopter(CityMaterials materials, byte paint, byte trim)
    {
        const int size = VoxelBody.ChunkSize;
        var helicopter = new VoxelBody("helicopter", size, 0.4f) { WorldShade = true };

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - size / 2;
            float across = z + 0.5f - size / 2;

            if (Ellipsoid(along - 3f, up, across, 7f, 3.4f, 3.2f) <= 1f)
            {
                bool nose = along > 5.5f && up > -1f;
                helicopter.Set(x, y, z, nose ? materials.Window : up < -2f ? trim : paint);
                continue;
            }

            bool boom = along is < -3f and > -14f && MathF.Abs(up - 1.5f) < 0.6f && MathF.Abs(across) < 0.6f;
            bool fin = along is < -12f and > -14.5f && up is > 1f and < 6f && MathF.Abs(across) < 0.6f;
            bool mast = MathF.Abs(along - 3f) < 0.6f && MathF.Abs(across) < 0.6f && up is > 3f and < 6f;
            if (boom || fin || mast)
            {
                helicopter.Set(x, y, z, fin ? trim : paint);
                continue;
            }

            bool skid = MathF.Abs(MathF.Abs(across) - 3f) < 0.6f && MathF.Abs(up + 5.5f) < 0.6f && along is > -4f and < 9f;
            bool strut = MathF.Abs(MathF.Abs(across) - 3f) < 0.6f && up is < -3f and > -5.5f && (MathF.Abs(along) < 0.6f || MathF.Abs(along - 6f) < 0.6f);
            if (skid || strut) helicopter.Set(x, y, z, materials.Steel);

            bool lamp = MathF.Abs(along - 4f) < 0.6f && MathF.Abs(across) < 0.6f && MathF.Abs(up + 3.8f) < 0.6f;
            if (lamp) helicopter.Set(x, y, z, materials.Lamp);
        }

        return helicopter;
    }

    /// <summary>Two blades across each other, lying flat: the rotor turns about its body's own up</summary>
    private static VoxelBody BuildRotor(CityMaterials materials)
    {
        const int size = VoxelBody.ChunkSize;
        var rotor = new VoxelBody("rotor", size, 0.4f) { WorldShade = true };

        for (int i = 1; i < size - 1; i++)
        {
            rotor.Set(i, size / 2, size / 2, materials.Steel);
            rotor.Set(size / 2, size / 2, i, materials.Steel);
        }

        return rotor;
    }

    /// <summary>A gull with its wings out: white, the wings grey with dark tips, a yellow beak</summary>
    private static VoxelBody BuildGull(CityMaterials materials)
    {
        const int size = VoxelBody.ChunkSize;
        var gull = new VoxelBody("gull", size, 0.06f) { WorldShade = true };

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - size / 2;
            float across = z + 0.5f - size / 2;

            if (Ellipsoid(along, up, across, 5.5f, 1.8f, 1.8f) <= 1f || Ellipsoid(along - 5.5f, up - 0.8f, across, 1.8f, 1.6f, 1.6f) <= 1f)
            {
                gull.Set(x, y, z, materials.SignWhite);
                continue;
            }

            if (along is > 7f and < 9f && MathF.Abs(up - 0.6f) < 0.6f && MathF.Abs(across) < 0.6f)
            {
                gull.Set(x, y, z, materials.Awnings[3]);
                continue;
            }

            // The wings: up from the shoulder and down again to the tip, and narrower as they go
            float span = MathF.Abs(across);
            if (span is < 1.5f or > 13f) continue;

            float lift = span < 6f ? span * 0.35f : 2.1f - (span - 6f) * 0.25f;
            float chord = 3f - span * 0.17f;
            bool wing = MathF.Abs(up - lift) < 0.6f && MathF.Abs(along - 0.5f + span * 0.12f) < chord;
            if (wing) gull.Set(x, y, z, span > 10.5f ? materials.Steel : materials.TowerFrame[0]);
        }

        return gull;
    }

    /// <summary>An airliner: a white tube with a row of windows, swept wings with an engine under each, a blue tail, and lamps on the wingtips</summary>
    private static VoxelBody BuildAirliner(CityMaterials materials)
    {
        const int size = 2 * VoxelBody.ChunkSize;
        const float halfLong = 28f;
        var airliner = new VoxelBody("airliner", size, 1f) { WorldShade = true };

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float along = x + 0.5f - size / 2;
            float up = y + 0.5f - size / 2;
            float across = z + 0.5f - size / 2;
            if (MathF.Abs(along) > halfLong) continue;

            // The tube, drawn in to the nose and, rising a little, to the tail
            float girth = 2.7f * MathF.Min(1f, MathF.Min((halfLong - along) / 6f + 0.3f, (along + halfLong) / 12f + 0.25f));
            float rise = along < -16f ? (-16f - along) * 0.12f : 0f;
            float fromAxis = MathF.Sqrt((up - rise) * (up - rise) + across * across);
            if (fromAxis <= girth)
            {
                bool window = MathF.Abs(up - 0.5f) < 0.5f && fromAxis > girth - 1f && MathF.Abs(along) < 20f && (x & 1) == 0;
                airliner.Set(x, y, z, window ? materials.Window : materials.SignWhite);
                continue;
            }

            float span = MathF.Abs(across);

            bool wing = span < 26f && MathF.Abs(up + 1.5f) < 0.5f && MathF.Abs(along - (3f - span * 0.45f)) < 5f - span * 0.14f;
            bool tip = wing && span > 25f;
            bool engine = MathF.Abs(span - 9f) < 1.6f && MathF.Abs(up + 3.2f) < 1.3f && along is > -3f and < 4f;
            bool fin = span < 1f && along < -19f && up > 1f && up < 2f + (-19f - along) * 1.1f && up < 11f;
            bool tailplane = span < 9f && MathF.Abs(up - 2.5f) < 0.5f && along < -21f && along > -27f + span * 0.3f;

            if (tip) airliner.Set(x, y, z, materials.Lamp);
            else if (engine) airliner.Set(x, y, z, materials.Steel);
            else if (wing || tailplane) airliner.Set(x, y, z, materials.TowerFrame[0]);
            else if (fin) airliner.Set(x, y, z, materials.Awnings[2]);
        }

        return airliner;
    }

    /// <summary>1 on the surface of an ellipsoid about the origin, less inside it, more outside</summary>
    private static float Ellipsoid(float x, float y, float z, float halfX, float halfY, float halfZ)
        => x * x / (halfX * halfX) + y * y / (halfY * halfY) + z * z / (halfZ * halfZ);
}
