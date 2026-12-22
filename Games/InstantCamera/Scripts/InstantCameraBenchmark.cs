using Raylib_cs;
using System.Diagnostics;
using System.Numerics;
using VoxelEngine.Core;
using VoxelEngine.Scenes;

namespace Games.InstantCamera;

/// <summary>
/// The measuring flights for <c>--bench</c>: three fixed camera runs, over a boulevard into
/// downtown, along the beach, and along the mountains with the whole basin in view. At each the
/// world is given time to fill; then a still view and a flight are measured, and a photograph
/// is taken, put down a few metres further on and taken back, which is what the game is for and
/// its heaviest moment. At the end the run goes back downtown once more, for what arriving in
/// the middle of the traffic costs.
///
/// One line per step. The numbers that matter are the worst frames, because a stall is what a
/// player feels. The streets get their cars from a fixed seed and nobody at the machine is
/// listened to, so two runs are the same run.
/// </summary>
internal sealed class InstantCameraBenchmark
{
    /// <summary>The seed the cars are drawn from during a measuring run</summary>
    public const int Seed = 20;

    private const float FlightMetres = 300f;
    private const float StillSeconds = 3f;
    private const float FlySeconds = 10f;
    private const float LieSeconds = 1.5f;
    private const float LiftSeconds = 0.5f;

    /// <summary>Metres the photograph is put down further on than it was taken: into the middle of what it shows</summary>
    private const float PutDownAhead = 8f;

    private const float MaxWaitSeconds = 60f;
    private const int IdleFrames = 20;

    /// <summary>A flight: where the feet are at its start and its end, what the eye is on from a point of it, and how deep its photograph reaches</summary>
    private sealed record Flight(string Name, Vector3 From, Vector3 To, Func<Vector3, Vector3> LookAt, float PhotoDepth);

    private enum Step { Arrive, Still, Fly, Shoot, Develop, StepIn, Lie, Lift, Done }

    private static readonly Flight[] Flights = { Downtown(), Beach(), Mountains() };

    /// <summary>Where a measuring run starts: at the beginning of its first flight</summary>
    public static CityStart FirstPlace => new(Flights[0].From, Flights[0].Name);

    private readonly InstantCameraGame _game;
    private readonly VoxelTerrainScene _scene;
    private readonly GameContext _context;
    private readonly List<float> _samples = new();
    private readonly Stopwatch _run = Stopwatch.StartNew();

    private int _flight;
    private Step _step = Step.Arrive;
    private float _stepTime;
    private int _idle;
    private bool _skipSample;

    /// <summary>Only the arrival is wanted from the place the run is at now: the last stop, back downtown</summary>
    private bool _arrivalOnly;

    private double _travelMs = double.NaN;
    private double _shutterMs;
    private double _placeMs;
    private double _takeBackMs;
    private float _developSeconds;
    private float _photoDepth;
    private long _keptBytes;
    private int _pieces;
    private float _worstWhilePhotographing;

    public InstantCameraBenchmark(InstantCameraGame game, VoxelTerrainScene scene, GameContext context)
    {
        _game = game;
        _scene = scene;
        _context = context;

        // Flown, not walked: nothing is to pull the camera down or push it out of a piece put down around it
        scene.AllowPlayerControl = false;
        scene.Godmode = true;

        Stand(Flights[0], Flights[0].From);
    }

    /// <summary>North up a boulevard, twelve metres over the road, from the houses into the towers</summary>
    private static Flight Downtown()
    {
        float x = CityGrid.LineX(0);
        const float height = CityTerrain.CityLevel + 12f;

        return new Flight("Downtown", new Vector3(x, height, 260f), new Vector3(x, height, 260f - FlightMetres),
            at => at + new Vector3(0f, -12f, -100f), PhotoDepth: 80f);
    }

    /// <summary>East along the southern shore, a little way up the sand, looking along the beach and in towards the city</summary>
    private static Flight Beach()
    {
        const float height = CityTerrain.SeaLevel + 9f;
        const float inland = 25f;

        var from = new Vector3(-FlightMetres * 0.5f, height, SouthShore(-FlightMetres * 0.5f, inland));
        var to = new Vector3(FlightMetres * 0.5f, height, SouthShore(FlightMetres * 0.5f, inland));

        Vector3 along = Vector3.Normalize(to - from);
        Vector3 view = Vector3.Normalize(along * 0.82f - Vector3.UnitZ * 0.57f) * 100f - Vector3.UnitY * 8f;

        return new Flight("Beach", from, to, at => at + view, PhotoDepth: 200f);
    }

    /// <summary>East along the front of the northern range, above everything that stands there, with the eye on downtown</summary>
    private static Flight Mountains()
    {
        const float z = -930f;
        const float clear = 25f;

        int highest = 0;
        for (float x = -FlightMetres * 0.5f; x <= FlightMetres * 0.5f; x += 4f)
            highest = Math.Max(highest, CityTerrain.Sample((int)x, (int)z).Ground);

        var from = new Vector3(-FlightMetres * 0.5f, highest + clear, z);
        var to = new Vector3(FlightMetres * 0.5f, highest + clear, z);
        var downtown = new Vector3(CityTerrain.Downtown.X, CityTerrain.CityLevel + 60f, CityTerrain.Downtown.Y);

        return new Flight("Mountains", from, to, _ => downtown, PhotoDepth: 1000f);
    }

    /// <summary>The z at which the southern shore lies that many metres inland of the water line, at an x</summary>
    private static float SouthShore(float x, float inland)
    {
        float land = 800f;
        float sea = 1700f;

        for (int i = 0; i < 24; i++)
        {
            float middle = (land + sea) * 0.5f;
            if (CityTerrain.SeaDistance(x, middle) > -inland) sea = middle;
            else land = middle;
        }

        return land;
    }

    private Flight Here => Flights[_flight];

    private void Stand(Flight flight, Vector3 at)
    {
        _scene.Player.Teleport(at);
        _scene.Player.PointAt(_scene.Player.CameraOnly().Position + (flight.LookAt(at) - at));
    }

    /// <summary>One frame of the run; call it before the game's own step</summary>
    public void Update()
    {
        float frame = Raylib.GetFrameTime();

        // The frame that wrote a screenshot is not the game's to answer for
        if (_skipSample) _skipSample = false;
        else _samples.Add(frame * 1000f);

        _stepTime += frame;

        switch (_step)
        {
            case Step.Arrive:
                bool idle = _scene.Meshes.PendingChunks == 0 && _scene.World.PendingLoads == 0;
                _idle = idle ? _idle + 1 : 0;
                if (_idle < IdleFrames && _stepTime < MaxWaitSeconds) break;

                ReportArrival();
                if (_arrivalOnly) Finish();
                else Next(Step.Still);
                break;

            case Step.Still:
                if (_stepTime < StillSeconds) break;

                ReportFrames("still");
                Raylib.TakeScreenshot($"bench-{Here.Name.ToLowerInvariant()}.png");
                _skipSample = true;
                Next(Step.Fly);
                break;

            case Step.Fly:
                float share = MathF.Min(1f, _stepTime / FlySeconds);
                Stand(Here, Vector3.Lerp(Here.From, Here.To, share));
                if (share < 1f) break;

                ReportFrames("fly");
                Next(Step.Shoot);
                break;

            case Step.Shoot:
                _game.PhotoDepth = Here.PhotoDepth;
                _worstWhilePhotographing = 0f;

                long shutter = Stopwatch.GetTimestamp();
                _game.TakePhoto();
                _shutterMs = Stopwatch.GetElapsedTime(shutter).TotalMilliseconds;

                _photoDepth = _game.InHand!.Depth;
                Next(Step.Develop);
                break;

            case Step.Develop:
                if (!_game.InHand!.Ready && _stepTime < MaxWaitSeconds) break;

                _developSeconds = _stepTime;
                KeepWorst();

                // The scene takes the camera there in this frame; the print goes down in the next
                Vector3 ahead = Vector3.Normalize(Here.LookAt(Here.To) - Here.To) * PutDownAhead;
                Stand(Here, Here.To + ahead);
                Next(Step.StepIn);
                break;

            case Step.StepIn:
                _pieces = _scene.Bodies.Count;

                long place = Stopwatch.GetTimestamp();
                _game.PlacePhoto();
                _placeMs = Stopwatch.GetElapsedTime(place).TotalMilliseconds;

                _pieces = _scene.Bodies.Count - _pieces;
                _keptBytes = _game.KeptBytes;
                KeepWorst();
                Next(Step.Lie);
                break;

            case Step.Lie:
                if (_stepTime < LieSeconds) break;

                KeepWorst();
                ReportFrames("put down");

                long takeBack = Stopwatch.GetTimestamp();
                _game.TakeBack();
                _takeBackMs = Stopwatch.GetElapsedTime(takeBack).TotalMilliseconds;
                Next(Step.Lift);
                break;

            case Step.Lift:
                if (_stepTime < LiftSeconds) break;

                KeepWorst();
                ReportPhotograph();
                Travel();
                break;

            case Step.Done:
                _context.RequestQuit();
                break;
        }
    }

    /// <summary>On to the next flight, or after the last one back to the first, for the arrival alone</summary>
    private void Travel()
    {
        _arrivalOnly = _flight == Flights.Length - 1;
        _flight = (_flight + 1) % Flights.Length;

        long started = Stopwatch.GetTimestamp();
        _game.TravelTo(new CityStart(Here.From, Here.Name));
        _travelMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        Stand(Here, Here.From);
        Next(Step.Arrive);
    }

    private void Next(Step next)
    {
        _step = next;
        _stepTime = 0f;
        _idle = 0;
        _samples.Clear();
    }

    private void Finish()
    {
        Console.WriteLine($"[bench] done after {_run.Elapsed.TotalSeconds:0} s");
        Next(Step.Done);
        _context.RequestQuit();
    }

    private void KeepWorst()
    {
        foreach (float ms in _samples)
            _worstWhilePhotographing = MathF.Max(_worstWhilePhotographing, ms);
    }

    private void Line(string step, string text) => Console.WriteLine($"[bench] {Here.Name,-9} {step,-8} | {text}");

    /// <summary>
    /// What arriving cost: the call that moves the player and builds the ground under them, the
    /// longest frame after it, which has the first cars in it, and how long the view took to fill
    /// </summary>
    private void ReportArrival()
    {
        float worst = 0f;
        foreach (float ms in _samples) worst = MathF.Max(worst, ms);

        string travel = double.IsNaN(_travelMs) ? "the game's start" : $"travel {_travelMs:0} ms";
        string filled = _stepTime < MaxWaitSeconds ? $"view filled after {_stepTime:0.0} s" : $"view still filling after {_stepTime:0} s";

        Line("arrive", $"{travel} | worst frame {worst:0.0} ms | {filled} | {Standing()}");
    }

    private void ReportFrames(string step)
    {
        if (_samples.Count == 0) return;

        float[] sorted = _samples.ToArray();
        Array.Sort(sorted);

        float sum = 0f;
        int over = 0;
        foreach (float ms in sorted)
        {
            sum += ms;
            if (ms > 16.7f) over++;
        }

        float p99 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99f))];

        Line(step, $"{_stepTime,5:0.0} s {sorted.Length,5} frames | avg {sum / sorted.Length:0.00} ms | p99 {p99:0.00} ms | " +
                   $"max {sorted[^1]:0.00} ms | over 16.7 ms: {over} | {Standing()}");
    }

    private void ReportPhotograph()
        => Line("photo", $"{_photoDepth:0} m deep | shutter {_shutterMs:0.0} ms | developed after {_developSeconds:0.00} s | " +
                         $"put down {_placeMs:0.0} ms ({_pieces} pieces, {_keptBytes / (1024f * 1024f):0.0} MB kept) | " +
                         $"taken back {_takeBackMs:0.0} ms | worst frame {_worstWhilePhotographing:0.0} ms | {Standing()}");

    /// <summary>What stands in the world and in memory right now</summary>
    private string Standing()
    {
        const long megabyte = 1024 * 1024;

        return $"cars {_game.CarReport} | bodies {_scene.Bodies.Count} | " +
               $"tris {_scene.Meshes.TotalTriangles / 1000}k world, {_scene.BodyTriangles / 1000}k bodies | " +
               $"gpu {(_scene.Meshes.GpuBytes + _scene.BodyGpuBytes) / megabyte} MB | chunks {_scene.World.LoadedChunkCount} | " +
               $"heap {GC.GetTotalMemory(false) / megabyte} MB | rss {Environment.WorkingSet / megabyte} MB";
    }
}
