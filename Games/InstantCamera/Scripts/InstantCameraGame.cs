using Raylib_cs;
using System.Numerics;
using VoxelEngine.Audio;
using VoxelEngine.Config;
using VoxelEngine.Core;
using VoxelEngine.Input;
using VoxelEngine.MathTools;
using VoxelEngine.Rendering;
using VoxelEngine.Scenes;
using VoxelEngine.UI;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// An instant camera for the voxel world, after Viewfinder: photograph a piece of the world
/// through the square frame, hold the print up somewhere else, and put it down. What was in the
/// frame there makes way, and the photographed pieces stand where the picture shows them, at
/// whatever angle it was held. The pieces are free voxel bodies with their own grids, so they
/// keep every block and every sculpted detail at any angle.
///
/// The print put down last is not final: it can be moved block by block, or taken back into
/// the hand, and then the place is exactly what it was. A few prints fit in the pocket.
///
/// The camera can also cut out instead of copying: then a photograph takes what it shows
/// along, the street, the bridge, the car, and leaves a hole where it was.
///
/// And any car can be driven: the player gets in, and a print put down ahead of them is a
/// ramp, a wall or a missing bridge a moment later.
///
/// Whatever a cut leaves without a hold falls: the top of a tower whose middle a photograph
/// took, the crown of a palm without its trunk, a print put down where it touches nothing.
///
/// The world is a city loosely after Los Angeles, with towers, palms, a beach and wooded hills
/// under snowy mountains, and every game starts somewhere else in it. Cars drive its streets;
/// they are voxel bodies too, so a photograph takes them along, whole or cut, and put down
/// they go on by what is left of them.
/// </summary>
[GameDefinition("InstantCamera", "Instant Camera", "Photograph a piece of the world and put it down somewhere else")]
public sealed class InstantCameraGame : Game
{
    /// <summary>Side of the square viewfinder as a share of the screen height</summary>
    private const float FrameShare = 0.62f;

    /// <summary>Radians per second the raised print turns while Q or E is held</summary>
    private const float RollSpeed = 1.4f;

    private const float MinDepth = 4f;

    /// <summary>A kilometre: about as far as the world is loaded around the player and the fog lets them see</summary>
    private const float MaxDepth = 1000f;

    /// <summary>
    /// How much one notch of the wheel stretches or shortens the photograph. A factor rather than
    /// metres: short depths can still be set to the metre, and the far end is not a hundred notches away.
    /// </summary>
    private const float DepthStep = 1.12f;

    /// <summary>A low afternoon sun from the south-west: warm light on the city and the mountains behind it</summary>
    private const float SunAngle = 130f;

    /// <summary>Where N turns the sun to for the night: well under the horizon, with the moon high</summary>
    private const float NightSunAngle = 250f;

    /// <summary>Degrees a second the sun travels while N turns day into night or back</summary>
    private const float SunTurnSpeed = 60f;

    private const string SettingsKey = "InstantCamera/City";

    /// <summary>
    /// A jetpack for a city of towers: with the engine's own thrust and tank it turns round at
    /// about ninety metres, with these it goes over the tallest tower on one tank, with some left
    /// to pick a roof to land on.
    /// </summary>
    internal const float JetpackThrust = 45f;
    internal const float JetpackFuelSeconds = 8f;

    /// <summary>Metres a view along the ground has to stay open to count as fully open</summary>
    private const float OpenViewDistance = 120f;

    private CityGenerator _city = null!;
    private VoxelTerrainScene _scene = null!;
    private TerrainSettings _settings = null!;
    private IBodyHost _host = null!;
    private Cars _cars = null!;
    private Driving _driving = null!;
    private FerrisWheel _wheel = null!;
    private NightLights _night = null!;
    private Sky _sky = null!;
    private Falling _falling = null!;
    private float? _sunTarget;
    private ViewModelPainter _painter = null!;
    private readonly Hands _hands = new();

    /// <summary>The measuring flights of a run started with --bench, which then drive the game instead of the player</summary>
    private InstantCameraBenchmark? _benchmark;

    /// <summary>Prints the player carries at most; with the pocket full, a new photograph takes the place of the one in the hand</summary>
    private const int PocketSize = 5;

    /// <summary>Seconds after putting a print down for which the keys that move it and take it back are named on screen</summary>
    private const float PutHintSeconds = 10f;

    /// <summary>The prints the player carries, in the order they were taken, and which of them is in the hand</summary>
    private readonly List<Photograph> _prints = new();
    private int _inHand = -1;

    /// <summary>
    /// The print that was put down last, with what it did to the world, the pose it lies in and
    /// where the player stood: until the next one is put down it can be moved and taken back
    /// </summary>
    private sealed record PutDown(Photograph Print, Photograph.Placement Placement, CameraPose Pose, Vector3 StoodAt);

    private PutDown? _down;
    private float _sincePut = float.MaxValue;

    /// <summary>A photograph takes what it shows along and leaves a hole where it was; off, it leaves the world as it is</summary>
    private bool _cutting;

    /// <summary>
    /// The hole the last photograph cut, and where the player stood: until something else is
    /// done to the world it can be filled again. This and <see cref="_down"/> are never both
    /// there: only the last thing the camera did to the world can be undone.
    /// </summary>
    private sealed record CutAway(Photograph.Hole Hole, Vector3 StoodAt);

    private CutAway? _cut;
    private float _sinceCut = float.MaxValue;

    /// <summary>
    /// The player has stayed near the print they put down, so the ground it lies in is still
    /// loaded and the print can be moved. Once they have been further away it cannot, though
    /// it can still be taken back.
    /// </summary>
    private bool _stayedNear;

    private bool _aiming;
    private bool _shootWhenUp;
    private bool _printRaised;
    private float _roll;

    /// <summary>A print held nearly straight goes down straight; off, it goes down exactly as held</summary>
    private bool _snapping = true;

    /// <summary>The list of all keys lies over the view</summary>
    private bool _allKeys;

    /// <summary>How the raised print is straightened right now, for the note under it</summary>
    private Snap _snap;

    /// <summary>Blocks the raised print would be moved up, or down, to stand on the ground that is there</summary>
    private int _settled;

    /// <summary>Metres the raised print, held tilted, would be moved up or down for its floor to begin on the ground</summary>
    private float _ramped;

    /// <summary>How the raised print is drawn turned against the view; it follows where it will go, quickly but without a jump</summary>
    private Quaternion _heldShown = Quaternion.Identity;
    private float _depth = 40f;
    private Vector3 _lastPosition;

    /// <summary>Where the game started, for the status line; shown in the first frame, after the host's own title</summary>
    private string? _greeting;

    public override Camera3D Camera => _scene.Camera;

    public override IReadOnlyList<string> ControlHints => Controls.ForMenu();

    public override void Load()
    {
        _city = new CityGenerator();
        CarMaterials carMaterials = CarMaterials.Register();

        // A measuring run starts where its first flight does, with the same cars every time
        bool measuring = Context.Benchmark;
        CityStart start = measuring ? InstantCameraBenchmark.FirstPlace : _city.PickStart(Random.Shared);
        _settings = CitySettings();

        _scene = new VoxelTerrainScene(Context, new VoxelTerrainOptions
        {
            SaveSlot = "instant-camera",
            Generator = _city,
            Spawn = start.Feet,
            SpawnOnSurface = false, // the start is picked on open ground, not on whatever roof or crown tops the column
            Mode = TerrainMode.Blocks,
            AllowEditing = false,
            RunDayNight = false,
            SunAngleDegrees = SunAngle,
            Jetpack = true,
            Godmode = true,

            // The city keeps dials of its own: the gallery's were tuned for a meadow a few
            // hundred metres across, and its fog would hide the skyline and the mountains. A
            // few clouds, high above the peaks: from up there a dense layer reads as a ceiling.
            SettingsKey = SettingsKey,
            Settings = _settings,
        });

        _host = new SceneHost(_scene);
        _cars = new Cars(_host, _city.Materials, carMaterials, measuring ? new Random(InstantCameraBenchmark.Seed) : Random.Shared);
        _cars.Crashed += OnCrash;
        _cars.BrokeOff += OnBrokeOff;
        _driving = new Driving(_scene, _cars);
        _wheel = new FerrisWheel(_host, _city.Landmark<Pier>().Hub, _city.Materials);
        _sky = new Sky(_host, _city.Materials, _city.Landmark<Pier>().Hub, measuring ? new Random(InstantCameraBenchmark.Seed) : Random.Shared);
        _night = new NightLights(_scene.World, _city.Materials.Lamp, _city.Landmarks.Select(landmark => landmark.Floodlight).OfType<PointLight>().ToList());

        _falling = new Falling(_host, _scene.PrepareBodies);
        _falling.CameLoose += OnCameLoose;
        _falling.Landed += OnLanded;
        _falling.Crumbled += OnCrumbled;

        // Pieces lie at any angle and meet the ground in small ledges: walk up those instead of
        // jumping at every one. A whole block still takes a jump.
        _scene.Player.StepHeight = 0.55f;

        // The sun's direction exists only after its first update, and the view is chosen with the sun at the player's back
        _scene.DayNight.Update(0f);
        Face(start);
        _lastPosition = _scene.Player.Position;
        _greeting = $"{start.Place} | T takes you somewhere else";

        _painter = new ViewModelPainter();

        Context.Audio.Define("shutter", new SfxShape(0.09f, 2400f, 700f, 0.85f, 28f));
        Context.Audio.Define("place", new SfxShape(0.5f, 180f, 760f, 0.35f, 3.5f));
        Context.Audio.Define("crash", new SfxShape(0.22f, 140f, 55f, 0.9f, 9f));
        Context.Audio.Define("thud", new SfxShape(0.7f, 110f, 38f, 0.85f, 4.5f));

        if (measuring) _benchmark = new InstantCameraBenchmark(this, _scene, Context);
    }

    /// <summary>The scene as the cars and the photographs need it: the world, and the bodies to put theirs among</summary>
    private sealed class SceneHost(VoxelTerrainScene scene) : IBodyHost
    {
        public VoxelWorld World => scene.World;
        public IReadOnlyList<VoxelBody> Bodies => scene.Bodies;
        public void AddBody(VoxelBody body) => scene.AddBody(body);
        public void RemoveBody(VoxelBody body) => scene.RemoveBody(body);
        public void WithdrawBody(VoxelBody body) => scene.WithdrawBody(body);
    }

    /// <summary>
    /// A car hit something: dust where it happened, a thud that is louder the harder and the
    /// nearer it was, and close by, as at the wheel of that car, a jolt
    /// </summary>
    private void OnCrash(Vector3 position, float knock)
    {
        _scene.Particles.SpawnSmoke(position, Vector3.UnitY * 1.5f, 6, 1.2f);

        float distance = Vector3.Distance(position, _scene.Camera.Position);
        float volume = Math.Clamp(knock / 12f, 0.15f, 0.9f) * Math.Clamp(1f - distance / 120f, 0f, 1f);
        if (volume > 0.02f) Context.Audio.Play("crash", volume, 0.8f + Random.Shared.NextSingle() * 0.4f);

        const float felt = 14f;
        if (distance < felt) _scene.Shake(Math.Clamp(knock / 30f, 0.04f, 0.4f) * (1f - distance / felt));
    }

    /// <summary>A voxel broke off a car: it flies off as a piece of debris in its own colour, away from what the car hit</summary>
    private void OnBrokeOff(Vector3 position, Vector3 away, byte block)
    {
        Random random = Random.Shared;
        var scatter = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() * 0.6f, random.NextSingle() - 0.5f);

        _scene.Particles.SpawnDebris(position, away * (1.5f + random.NextSingle() * 3f) + scatter * 5f + Vector3.UnitY * 2f,
            BlockRegistry.Get(block).BaseColor, CarModel.VoxelSize);
    }

    /// <summary>Something lost its hold and starts to fall: whatever stood on it has to look at what it stands on</summary>
    private void OnCameLoose(VoxelBody body)
    {
        _cars.LookAgain();

        if (_down != null && _down.Placement.Pieces.Contains(body)) Context.ShowStatus("It touches nothing here: it falls");
    }

    /// <summary>A bit too small to fall crumbled: each of its voxels goes as a crumb in its own colour, and is gone</summary>
    private void OnCrumbled(Vector3 position, byte block, float size)
    {
        Random random = Random.Shared;
        var scatter = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() * 0.5f, random.NextSingle() - 0.5f);

        _scene.Particles.SpawnDebris(position, scatter * 3f, BlockRegistry.Get(block).BaseColor, size * 0.6f);
    }

    /// <summary>
    /// A piece came down: dust around where it lies, a thud that is deeper the wider the piece
    /// and louder the faster and the nearer it was, and close by the ground shakes. A player it
    /// came down around is lifted out on top of it.
    /// </summary>
    private void OnLanded(Landing landing)
    {
        _cars.LookAgain();
        FreePlayer();

        // A piece that only settled by a hand's breadth makes no noise about it
        if (landing.Fell < 0.3f) return;

        Random random = Random.Shared;
        int puffs = Math.Clamp((int)(landing.Width / 2.5f), 2, 14);
        float size = Math.Clamp(landing.Width / 10f, 0.5f, 1.5f);

        for (int i = 0; i < puffs; i++)
        {
            float angle = random.NextSingle() * MathF.Tau;
            var away = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));

            _scene.Particles.SpawnSmoke(landing.At + away * (landing.Width * 0.35f * random.NextSingle()) + Vector3.UnitY * 0.3f,
                away * 2.5f + Vector3.UnitY * 1.2f, 5, size);
        }

        float distance = Vector3.Distance(landing.At, _scene.Camera.Position);
        float weight = Math.Clamp(landing.Width / 30f, 0.15f, 1f) * Math.Clamp(landing.Speed / 20f, 0.2f, 1f);
        float volume = weight * Math.Clamp(1f - distance / 300f, 0f, 1f);

        if (volume > 0.02f) Context.Audio.Play("thud", volume, 1.2f - 0.5f * Math.Clamp(landing.Width / 40f, 0f, 1f));

        const float felt = 60f;
        if (distance < felt) _scene.Shake(weight * 0.6f * (1f - distance / felt));
    }

    /// <summary>The city's dials: the saved ones, or its own defaults where nothing is saved yet</summary>
    private TerrainSettings CitySettings()
    {
        TerrainSettings settings = Context.Store.Load(SettingsKey, () => new TerrainSettings
        {
            FogStart = 450f,
            FogEnd = 1150f,
            CloudHeight = 300f,
            CloudCoverage = 0.15f,
            JetpackThrust = JetpackThrust,
            JetpackFuelSeconds = JetpackFuelSeconds,
        });

        // Dials saved before the city had a jetpack of its own still hold the engine's values,
        // which nobody chose. Those move up; a jetpack tuned by hand in the menu stays as it is.
        var engine = new TerrainSettings();
        if (settings.JetpackThrust == engine.JetpackThrust && settings.JetpackFuelSeconds == engine.JetpackFuelSeconds)
        {
            settings.JetpackThrust = JetpackThrust;
            settings.JetpackFuelSeconds = JetpackFuelSeconds;
        }

        return settings;
    }

    public override void Update(float dt)
    {
        if (_greeting != null)
        {
            Context.ShowStatus(_greeting);
            _greeting = null;
        }

        // A measuring run drives the game itself, and whoever is at the machine is not listened to
        _benchmark?.Update();
        bool playing = _benchmark == null;

        if (playing)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.G) && !_driving.AtTheWheel) ToggleGodmode();
            if (Raylib.IsKeyPressed(KeyboardKey.T)) Travel();
            if (Raylib.IsKeyPressed(KeyboardKey.N)) TurnDayAndNight();

            if (Raylib.IsKeyPressed(KeyboardKey.F))
            {
                _snapping = !_snapping;
                Context.ShowStatus(_snapping ? "Snapping on: a print held nearly straight goes down straight" : "Snapping off: a print goes down exactly as it is held");
            }

            if (Raylib.IsKeyPressed(KeyboardKey.H)) _allKeys = !_allKeys;

            if (Raylib.IsKeyPressed(KeyboardKey.X))
            {
                _cutting = !_cutting;
                Context.ShowStatus(_cutting ? "Cutting out: a photograph takes what it shows along" : "Copying: a photograph leaves the world as it is");
            }

            // With the print raised, E turns it
            if (Raylib.IsKeyPressed(KeyboardKey.E) && !_printRaised) GetInOrOut();

            if (Raylib.IsKeyPressed(KeyboardKey.C) && _driving.AtTheWheel)
            {
                _driving.SwitchView();
                Context.ShowStatus(_driving.FromBehind ? "Looking from behind the car" : "Looking from the roof of the car");
            }

            PickPrint();
        }

        bool leftPressed = playing && Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool leftDown = playing && Raylib.IsMouseButtonDown(MouseButton.Left);
        bool rightPressed = playing && Raylib.IsMouseButtonPressed(MouseButton.Right);

        // A click raises the print and the next lowers it: holding one button while clicking the
        // other does not work on a trackpad
        if (InHand == null) _printRaised = false;
        else if (rightPressed && !_aiming) _printRaised = !_printRaised;

        bool place = false;

        if (_printRaised)
        {
            float turn = (Raylib.IsKeyDown(KeyboardKey.Q) ? 1f : 0f) - (Raylib.IsKeyDown(KeyboardKey.E) ? 1f : 0f);
            _roll += turn * RollSpeed * dt;

            if (leftPressed && _hands.PrintUp)
            {
                // Until the picture shows, the pieces are still being meshed: putting them down
                // now would have to wait for that in the middle of a frame
                if (InHand!.Ready) place = true;
                else Context.ShowStatus("Still developing");
            }
        }
        else
        {
            // Holding the button brings the camera to the eye; letting go takes the photograph,
            // at once if the camera is up, or the moment it gets there after a quick click
            if (leftPressed)
            {
                _aiming = true;
                _shootWhenUp = false;
            }

            if (_aiming && !leftDown) _shootWhenUp = true;

            float wheel = playing ? Raylib.GetMouseWheelMove() : 0f;
            if (wheel != 0f)
            {
                // Never past what can be photographed from here, or the wheel would turn on without any effect
                _depth = Math.Clamp(_depth * MathF.Pow(DepthStep, wheel), MinDepth, Photograph.Reach(_scene, _scene.Camera, TanHalf(), MaxDepth));
                Context.ShowStatus($"Photo depth {_depth:0} m"); // the status line shows even without the in-game readouts
            }
        }

        TurnTheSun(dt);

        _sky.Update(dt);

        // Before the scene moves the player: what lands this frame is under their feet in it
        _falling.Eye = _scene.Camera.Position;
        _falling.Update(dt, _settings.Gravity);

        // The big wheel takes whoever stands in a gondola round with it, before the scene moves them on the floor they stand on
        Vector3 carried = _wheel.Update(dt, _scene.Player.Position);
        if (!_scene.Godmode && !_driving.AtTheWheel)
        {
            _lastPosition += carried - _scene.Player.Position;
            _scene.Player.Position = carried;
        }

        // At the wheel the car carries the player: their eye is put where it belongs before the scene builds the view from it
        if (!_driving.Update(dt, playing, framing: _aiming || _printRaised)) Context.ShowStatus("The car is gone from under you");

        _scene.ShowDebugGeometry = Context.DebugOverlay && playing;
        _scene.Update(dt);

        Vector3 position = _scene.Player.Position;
        float walked = new Vector2(position.X - _lastPosition.X, position.Z - _lastPosition.Z).Length();
        _lastPosition = position;

        bool onFoot = _scene.Player.IsGrounded && !_scene.Godmode && !_driving.AtTheWheel;
        _hands.Update(dt, _aiming, _printRaised, onFoot && dt > 0f ? walked / dt : 0f, onFoot);

        _night.Update(_scene.SteadyLights, position, TerrainShader.NightGlowAt(_scene.DayNight.Daylight01), Headlights());

        // Before the photograph, so it takes the cars where this frame shows them
        Camera3D view = _scene.Camera;
        _cars.Gravity = _settings.Gravity;
        _cars.Update(dt, position, view.Position, Vector3.Normalize(view.Target - view.Position));

        // The print turns to where it would go down, and a little of the way each frame: it clicks into line without a jolt
        CameraPose held = HeldPose(out _snap, out _settled, out _ramped);
        Quaternion againstView = Quaternion.Normalize(Quaternion.Conjugate(CameraPose.FromCamera(_scene.Camera).Rotation) * held.Rotation);
        _heldShown = _printRaised ? Quaternion.Slerp(_heldShown, againstView, 1f - MathF.Exp(-28f * dt)) : againstView;

        // After the scene's step, so the photograph and the print go with this frame's camera
        if (place) PlacePhoto();
        if (_aiming && _shootWhenUp && _hands.CameraUp) TakePhoto();

        // And after the cars' step, so a print that is moved or taken back finds them where this frame shows them
        _sincePut += dt;
        _sinceCut += dt;
        if (_down != null) _stayedNear &= StillLoaded(_down.StoodAt, position);
        if (playing) AdjustPutDown();

        // Every print in the pocket develops, not only the one in the hand
        foreach (Photograph print in _prints) print.Develop(dt);
    }

    /// <summary>N: from day into night, or on through the rest of the night into the next day</summary>
    private void TurnDayAndNight()
    {
        bool day = _scene.DayNight.Daylight01 > 0.5f;
        _sunTarget = day ? NightSunAngle : SunAngle;
        Context.ShowStatus(day ? "Night falls: the windows and the lamps come on" : "Day breaks");
    }

    /// <summary>The sun only ever goes forward: down in the west for the night, and up in the east again for the day</summary>
    private void TurnTheSun(float dt)
    {
        if (_sunTarget is not { } target) return;

        DayNightCycle sky = _scene.DayNight;
        float left = (target - sky.SunAngleDegrees + 360f) % 360f;
        float step = SunTurnSpeed * dt;

        if (left <= step)
        {
            sky.SunAngleDegrees = target;
            _sunTarget = null;
        }
        else
        {
            sky.SunAngleDegrees += step;
        }
    }

    /// <summary>Where the lights of the car the player drives fall: on the road a few metres ahead of it</summary>
    private Vector3? Headlights()
    {
        if (_cars.Driven is not { } car) return null;

        return car.Body.Position + car.Body.DirectionToWorld(Vector3.UnitX) * 7f + Vector3.UnitY * 1.2f;
    }

    /// <summary>E: into the car the player looks at or stands next to, or out of the one they are driving</summary>
    private void GetInOrOut()
    {
        if (_driving.AtTheWheel)
        {
            _driving.GetOut();
            _lastPosition = _scene.Player.Position;
            Context.ShowStatus("Out of the car: it stays where you left it");
        }
        else if (!_driving.GetIn())
        {
            Context.ShowStatus("No car within reach");
        }
        else
        {
            Context.ShowStatus(_driving.CarDrives
                ? "At the wheel: WASD drive, Space is the handbrake, C changes the view, E gets out"
                : "No engine, or no wheel that rolls: this one will not drive");
        }
    }

    /// <summary>
    /// The car the player sits in, which their own camera leaves alone: it is not in their
    /// pictures, and neither a print they put down nor a photograph that cuts out takes anything off it
    /// </summary>
    private VoxelBody? OwnCar => _cars.Driven?.Body;

    /// <summary>The print in the hand, if the pocket holds any</summary>
    internal Photograph? InHand => _inHand >= 0 ? _prints[_inHand] : null;

    /// <summary>Metres the next photograph is to reach</summary>
    internal float PhotoDepth
    {
        get => _depth;
        set => _depth = Math.Clamp(value, MinDepth, MaxDepth);
    }

    /// <summary>Bytes held on to for undoing the last thing the camera did to the world</summary>
    internal long KeptBytes => _down?.Placement.KeptBytes ?? _cut?.Hole.KeptBytes ?? 0;

    internal string CarReport => _cars.Report;

    /// <summary>The number keys and Tab bring another print of the pocket to hand</summary>
    private void PickPrint()
    {
        int wanted = _inHand;

        for (int slot = 0; slot < _prints.Count && slot < 9; slot++)
            if (Raylib.IsKeyPressed(KeyboardKey.One + slot))
                wanted = slot;

        if (Raylib.IsKeyPressed(KeyboardKey.Tab) && _prints.Count > 1) wanted = (_inHand + 1) % _prints.Count;
        if (wanted == _inHand) return;

        _inHand = wanted;
        _roll = 0f;
        _hands.Changed();
    }

    /// <summary>
    /// The arrow keys move the print that was put down last by a block, the way the player sees
    /// it: left, right, up and down, and with Shift away and closer. R takes it back into the
    /// hand. Not while the tuning menu is open, which those keys belong to then.
    /// </summary>
    private void AdjustPutDown()
    {
        if (Context.Tuning.IsOpen) return;

        if (Raylib.IsKeyPressed(KeyboardKey.R))
        {
            TakeBack();
            return;
        }

        if (_down == null) return;

        (Vector3 right, Vector3 up, Vector3 away) = PrintSnap.AxesSeenBy(CameraPose.FromCamera(_scene.Camera));
        bool depth = Raylib.IsKeyDown(KeyboardKey.LeftShift) || Raylib.IsKeyDown(KeyboardKey.RightShift);

        Vector3 step = Vector3.Zero;
        if (Raylib.IsKeyPressed(KeyboardKey.Left)) step -= right;
        if (Raylib.IsKeyPressed(KeyboardKey.Right)) step += right;
        if (Raylib.IsKeyPressed(KeyboardKey.Up)) step += depth ? away : up;
        if (Raylib.IsKeyPressed(KeyboardKey.Down)) step -= depth ? away : up;

        if (step == Vector3.Zero) return;

        if (_stayedNear) MovePutDown(step);
        else Context.ShowStatus("You have been too far away to move it still; R takes it back");
    }

    /// <summary>
    /// Is the ground a print was put down into still loaded for a player who has walked on?
    /// Moving the print cuts into the world again, and only loaded chunks can be cut. Chunks
    /// are dropped two further out than they are loaded, so what was there when the print went
    /// down is still there as long as the player stays within two chunks of where they stood.
    /// Taking a print back needs no such thing: that reaches chunks that were unloaded too.
    /// </summary>
    internal static bool StillLoaded(Vector3 stoodAt, Vector3 now)
    {
        int acrossX = ChunkOf(now.X) - ChunkOf(stoodAt.X);
        int acrossZ = ChunkOf(now.Z) - ChunkOf(stoodAt.Z);
        return acrossX * acrossX + acrossZ * acrossZ <= 4;

        static int ChunkOf(float metres) => (int)MathF.Floor(metres / Chunk.Size);
    }

    public override void UpdateAlways() => _scene.PumpMeshUploads();

    public override void DrawBackground() => _scene.DrawBackground();

    public override void DrawWorld()
    {
        _scene.Draw();

        _hands.Draw(_painter, CameraPose.FromCamera(_scene.Camera), InHand, _heldShown, TanHalf(),
            _scene.Camera.FovY, Context.ScreenWidth / (float)Context.ScreenHeight, _cutting);
    }

    /// <summary>
    /// The pose the raised print would be put down in: as the player holds it, turned by the
    /// roll; with snapping on, straightened if it is nearly straight, and then set on the
    /// ground if the ground is within a block or two. Held tilted, it is a ramp, and goes up
    /// or down until its floor begins on the ground.
    /// </summary>
    private CameraPose HeldPose(out Snap snap, out int settled, out float ramped)
    {
        CameraPose held = CameraPose.FromCamera(_scene.Camera, _roll);

        snap = Snap.Free;
        settled = 0;
        ramped = 0f;
        if (!_snapping || !_printRaised || InHand is not { } print) return held;

        Func<Vector3, bool> solid = Footing.SolidIn(_scene.World, _scene.Bodies);
        CameraPose straight = PrintSnap.Apply(print.Pose, held, out snap);

        if (snap == Snap.Free)
        {
            ramped = Footing.Ramp(print.RimFloors, print.Pose, straight, print.TanHalf, solid);
            return new CameraPose(straight.Position + Vector3.UnitY * ramped, straight.Rotation);
        }

        settled = Footing.Settle(print.RimFloors, print.Pose, straight, solid);
        return new CameraPose(straight.Position + Vector3.UnitY * settled, straight.Rotation);
    }

    internal void TakePhoto()
    {
        Photograph shot = Photograph.Take(_scene, _scene.Camera, TanHalf(), _depth, Photographed, OwnCar);
        if (_cutting) CutOut(shot);

        if (_prints.Count >= PocketSize && InHand is { } old)
        {
            old.Dispose();
            _prints.RemoveAt(_inHand);
            Context.ShowStatus("The pocket is full: the print in your hand made way for the new one");
        }

        _prints.Add(shot);
        _inHand = _prints.Count - 1;
        _aiming = false;
        _roll = 0f;

        _hands.Shot();
        Context.Audio.Play("shutter", 0.7f, 1f);
    }

    /// <summary>A photograph copied a body: whoever moves bodies of their own hears of it, so that the copy can move on when it is put down</summary>
    private void Photographed(VoxelBody source, VoxelBody copy)
    {
        _cars.Photographed(source, copy);
        _sky.Photographed(source, copy);
    }

    /// <summary>
    /// The photograph just taken has what it shows, and the world no longer does. Whatever the
    /// camera did to the world before is final from here on.
    /// </summary>
    private void CutOut(Photograph shot)
    {
        Photograph.Hole hole = shot.CutOut(_host, OwnCar);
        _cars.CutOut(hole);
        _sky.CutOut(hole);
        _falling.CutOut(hole);
        SortOutFlyers(hole);

        if (_down != null)
        {
            _hands.Gone(_down.Print);
            _down.Print.Dispose();
            _down = null;
        }

        _cut = new CutAway(hole, _scene.Player.Position);
        _sinceCut = 0f;
    }

    internal void PlacePhoto()
    {
        Photograph print = InHand!;
        CameraPose pose = HeldPose(out _, out _, out _);
        PutDown? before = _down;

        // The hole of a photograph that cut out what it shows stays from here on
        _cut = null;

        // The print leaves the pocket, and the next one in it comes to hand
        _prints.RemoveAt(_inHand);
        _inHand = Math.Min(_inHand, _prints.Count - 1);

        IReadOnlyList<(string Name, Flight Flight)> flyers = Put(print, pose, _scene.Player.Position);
        if (flyers.Count > 0) Context.ShowStatus(WhatFliesOn(flyers));

        _stayedNear = true;
        _hands.Placed(print, _heldShown);
        _printRaised = false;
        _roll = 0f;
        _sincePut = 0f;

        // Only one print can be taken back: the one before it stays where it lies for good.
        // Released after the hands were given the new one, which they may still have been showing.
        before?.Print.Dispose();

        FreePlayer();
        Context.Audio.Play("place", 0.6f, 1f);
    }

    /// <summary>
    /// Puts a print down in a pose and holds on to what that did, so that it can be moved or
    /// taken back. Says of every flyer in it whether it flies on from there.
    /// </summary>
    private IReadOnlyList<(string Name, Flight Flight)> Put(Photograph print, CameraPose pose, Vector3 stoodAt)
    {
        Photograph.Placement placement = print.Place(_host, pose, OwnCar);
        _cars.Placed(placement);
        IReadOnlyList<(string Name, Flight Flight)> flyers = _sky.Placed(placement);

        // Cars drive and flyers fly; every other piece lies where it is put, if anything holds it there
        _falling.Placed(placement, placement.Pieces.Where(piece => _cars.CarOf(piece) == null && !_sky.Flies(piece)), print.OnFrame);
        SortOutFlyers(placement.Hole);

        _down = new PutDown(print, placement, pose, stoodAt);
        return flyers;
    }

    /// <summary>
    /// After the camera cut into flyers or gave them back what it had cut: one that too little
    /// is left of to fly is a piece like any other from here on, and falls; one that is whole
    /// again is the sky's again
    /// </summary>
    private void SortOutFlyers(Photograph.Hole? hole)
    {
        if (hole == null) return;

        foreach (VoxelBody body in _sky.Grounded) _falling.Take(body);

        foreach (VoxelBody body in _sky.Aloft)
            if (_falling.Has(body))
                _falling.Release(body);
    }

    /// <summary>The line for a print with flyers in it: which of them fly on, or why none does</summary>
    internal static string WhatFliesOn(IReadOnlyList<(string Name, Flight Flight)> flyers)
    {
        string The(Flight flight) => "the " + string.Join(" and the ", flyers.Where(flyer => flyer.Flight == flight).Select(flyer => flyer.Name).Distinct());

        if (flyers.Any(flyer => flyer.Flight == Flight.FliesOn)) return $"Flying on from here: {The(Flight.FliesOn)}";
        if (flyers.Any(flyer => flyer.Flight == Flight.NoRoom)) return $"No room here for {The(Flight.NoRoom)} to fly: it waits until its way is free";

        return $"Too little of {The(Flight.TooLittle)} in the picture to fly";
    }

    /// <summary>Takes the print that was put down last out of the world again, and with it everything it did there</summary>
    private PutDown Lift()
    {
        PutDown down = _down!;

        // First what fell because of the print goes back, then the print itself
        _falling.Undo(down.Placement);

        down.Print.TakeBack(down.Placement);
        _cars.TakenBack(down.Placement);
        _sky.TakenBack(down.Placement);
        _falling.TakenBack(down.Placement);
        SortOutFlyers(down.Placement.Hole);
        _down = null;

        return down;
    }

    /// <summary>The print that was put down last is in the hand again, and the place is what it was</summary>
    internal void TakeBack()
    {
        if (_cut != null)
        {
            PutBack();
            return;
        }

        if (_down == null)
        {
            Context.ShowStatus("Nothing to take back");
            return;
        }

        PutDown down = Lift();

        _prints.Add(down.Print);
        _inHand = _prints.Count - 1;
        _printRaised = false;
        _roll = 0f;
        _sincePut = float.MaxValue;
        _hands.Returned(down.Print);

        Unbury(down.StoodAt);
        Context.Audio.Play("place", 0.5f, 1.6f);
        Context.ShowStatus("Taken back: the print is in your hand again");
    }

    /// <summary>
    /// What the last photograph cut out is in the world again, block for block and car for
    /// car. The photograph keeps its picture of it, as one that was copied does.
    /// </summary>
    private void PutBack()
    {
        CutAway cut = _cut!;
        _cut = null;
        _sinceCut = float.MaxValue;

        _falling.Undo(cut.Hole);

        cut.Hole.Fill();
        _cars.FilledIn(cut.Hole);
        _sky.FilledIn(cut.Hole);
        _falling.FilledIn(cut.Hole);
        SortOutFlyers(cut.Hole);

        Unbury(cut.StoodAt);
        Context.Audio.Play("place", 0.5f, 1.6f);
        Context.ShowStatus("Put back: what the photograph cut out is in the world again");
    }

    /// <summary>
    /// Moves the print that was put down last: it is taken back and put down again that much
    /// further on, so what it had cut away is whole again and the cut is made afresh
    /// </summary>
    private void MovePutDown(Vector3 step)
    {
        PutDown down = Lift();

        Put(down.Print, new CameraPose(down.Pose.Position + step, down.Pose.Rotation), down.StoodAt);
        _sincePut = 0f;

        Unbury(down.StoodAt);
        Context.Audio.Play("place", 0.3f, 1.3f);
    }

    /// <summary>
    /// What a print had cut away is back, and may have closed around the player: then they are
    /// put where they stood when they put the print down, which was free then and is again
    /// </summary>
    private void Unbury(Vector3 stoodAt)
    {
        if (_scene.Godmode || _driving.AtTheWheel) return;

        if (_scene.Player.IsBuried(_scene.World)) _scene.Player.Teleport(stoodAt);
        FreePlayer();
    }

    /// <summary>
    /// A piece put down around the player would hold them in place: lift them out on top of it.
    /// Past a few metres of rock they stay where they are, and the collision lets them walk out.
    /// </summary>
    private void FreePlayer()
    {
        if (_scene.Godmode || _driving.AtTheWheel) return;

        PlayerController player = _scene.Player;
        Vector3 start = player.Position;

        for (int step = 1; step <= 60 && _scene.BodiesOverlap(player.Bounds); step++)
            player.Teleport(start + Vector3.UnitY * (step * 0.1f));

        if (_scene.BodiesOverlap(player.Bounds)) player.Teleport(start);
    }

    /// <summary>Off to another random place in the city</summary>
    private void Travel() => TravelTo(_city.PickStart(Random.Shared));

    /// <summary>
    /// Off to a place in the city. The ground there is built before the player lands on it,
    /// which stalls a moment; the prints in the pocket come along.
    /// </summary>
    internal void TravelTo(CityStart start)
    {
        // The car stays behind
        if (_driving.AtTheWheel) _driving.GetOut();

        _scene.World.EnsureAround(start.Feet, 3);
        _scene.Player.Teleport(start.Feet);
        _scene.Meshes.BuildAllNow(start.Feet);

        Face(start);
        _lastPosition = start.Feet;
        Context.ShowStatus(start.Place);
    }

    /// <summary>At a landmark the player looks at it, or from it at what it is there for; anywhere else, down the longest open view</summary>
    private void Face(CityStart start)
    {
        if (start.LookAt is { } sight) _scene.Player.PointAt(sight);
        else FaceOpenView();
    }

    /// <summary>
    /// Turns the player towards the longest open view at eye height, leaning towards the skyline
    /// downtown and keeping the sun at their back, so the first thing they see is a lit street or
    /// a panorama rather than a wall or the glare.
    /// </summary>
    private void FaceOpenView()
    {
        PlayerController player = _scene.Player;
        Vector3 eye = player.CameraOnly().Position;

        Vector2 light = Vector2.Normalize(new Vector2(_scene.DayNight.SunDirection.X, _scene.DayNight.SunDirection.Z));
        var towardsDowntown = new Vector2(-eye.X, -eye.Z);
        towardsDowntown = towardsDowntown.Length() > 250f ? Vector2.Normalize(towardsDowntown) : Vector2.Zero;

        Vector2 best = Vector2.UnitX;
        float bestScore = float.MinValue;

        for (int i = 0; i < 32; i++)
        {
            float angle = i * MathF.Tau / 32f;
            var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

            float score = OpenDistance(eye, direction) / OpenViewDistance +
                          0.3f * Vector2.Dot(direction, light) +
                          0.35f * Vector2.Dot(direction, towardsDowntown);

            if (score <= bestScore) continue;
            bestScore = score;
            best = direction;
        }

        // High up, the view is the city below: look down onto it a little, elsewhere a little up
        float rise = eye.Y > CityTerrain.CityLevel + 40f ? -1.5f : 0.4f;
        player.PointAt(eye + new Vector3(best.X * 10f, rise, best.Y * 10f));
    }

    /// <summary>How far one can see along the ground in a direction before a block is in the way</summary>
    private float OpenDistance(Vector3 eye, Vector2 direction)
    {
        for (float distance = 1f; distance < OpenViewDistance; distance += 1f)
        {
            int x = (int)MathF.Floor(eye.X + direction.X * distance);
            int z = (int)MathF.Floor(eye.Z + direction.Y * distance);

            if (BlockRegistry.IsSolid(_scene.World.GetBlock(x, (int)MathF.Floor(eye.Y), z))) return distance;
        }

        return OpenViewDistance;
    }

    /// <summary>The square frame's opening, from the camera's vertical field of view</summary>
    private float TanHalf() => MathF.Tan(_scene.Camera.FovY * 0.5f * MathF.PI / 180f) * FrameShare;

    private void ToggleGodmode()
    {
        _scene.Godmode = !_scene.Godmode;
        Context.ShowStatus(_scene.Godmode ? "Godmode on: fly with WASD, Space up, Ctrl down" : "Godmode off");
    }

    /// <summary>What the keys depend on at this moment, for what the screen says about them</summary>
    private Situation Now() => new()
    {
        Aiming = _aiming,
        Cutting = _cutting,
        Prints = _prints.Count,
        PrintRaised = _printRaised,
        PrintArrived = _hands.PrintUp,
        Developed = InHand?.Ready ?? false,
        PutDown = _down != null,
        StayedNear = _stayedNear,
        JustPut = _sincePut < PutHintSeconds,
        CutOut = _cut != null,
        JustCut = _sinceCut < PutHintSeconds,
        AtTheWheel = _driving.AtTheWheel,
        CarDrives = _driving.CarDrives,
        CarInReach = _driving.InReach() != null,
        Godmode = _scene.Godmode,
        TuningOpen = Context.Tuning.IsOpen,
    };

    public override void DrawHud()
    {
        Situation now = Now();
        int middle = Context.ScreenWidth / 2;

        // What can be done right now, top left; with F3 the host's frame times stand over it and the game's own under it
        KeyHints.Draw(Controls.Line(now), 16, 44, 20);

        if (Context.DebugOverlay)
        {
            // Dark blue on the day's sky, and on the night's something that can be read
            Color aside = _scene.DayNight.Daylight01 < 0.45f ? Color.SkyBlue : Color.DarkBlue;

            Hud.Text($"Pieces {PieceReport()} | Photo {(InHand is { } held ? $"{held.Depth:0} m" : "none")} | Kept to take back {KeptBytes / (1024f * 1024f):0.0} MB", 10, 80, 20, aside);
            Hud.Text($"Cars {_cars.Report}", 10, 105, 20, aside);
        }

        if (_driving.AtTheWheel) DrawSpeed();

        DrawPocket();

        // Looking through the viewfinder, the frame is the aim; otherwise the crosshair is
        if (_hands.CameraUp)
        {
            string depth = $"depth {Photograph.Reach(_scene, _scene.Camera, TanHalf(), _depth):0} m";
            KeyHints.DrawNote(_cutting ? depth + " | cuts out what it shows" : depth, middle, UnderTheFrame(), 16);
        }
        else if (!_printRaised)
        {
            // At the wheel there is nothing to aim at, and from behind the dot would sit on the car
            if (!_driving.AtTheWheel)
            {
                Hud.Crosshair(Context.ScreenWidth, Context.ScreenHeight);

                if (Controls.GetIn.Works(now))
                    KeyHints.DrawCentred(new[] { new LinePart(Controls.GetIn, Controls.GetIn.Keys, Controls.GetIn.Short!(now)) }, middle, Context.ScreenHeight / 2 + 26, 16);
            }
        }
        else if (_hands.PrintUp)
        {
            // How the print will go down, said under it
            string note = _snap switch
            {
                Snap.Square => "straight: block on block",
                Snap.Level => "level",
                _ => _snapping ? "as held" : $"as held ({Controls.Snap.Keys}: snapping is off)",
            };

            if (_settled != 0) note += _settled < 0 ? ", set down on the ground" : ", lifted onto the ground";
            if (_ramped != 0f) note += ", a ramp: its floor begins on the ground";

            KeyHints.DrawNote(note, middle, UnderTheFrame(), 16);
        }

        if (_allKeys) KeyHints.DrawAll(now, Context.ScreenWidth, Context.ScreenHeight);
    }

    /// <summary>
    /// Where the word under the viewfinder's frame or under a raised print stands: right under
    /// it, unless that is where the host writes its status line, which in a window 720 high
    /// it is. Then it stands under that line, so that neither is written over the other.
    /// </summary>
    private int UnderTheFrame()
    {
        const int noteHigh = 16;
        int statusTop = Context.ScreenHeight - 130;
        int statusBottom = statusTop + 20;

        int y = (int)(Context.ScreenHeight * (0.5f + FrameShare * 0.5f)) + 10;
        return y + noteHigh > statusTop && y < statusBottom ? statusBottom + 6 : y;
    }

    /// <summary>How fast the car goes, in the corner where nothing else is; in reverse it says so</summary>
    private void DrawSpeed()
    {
        float speed = _driving.Speed;
        string text = speed < -0.5f ? $"R {-speed * 3.6f:0} km/h" : $"{MathF.Abs(speed) * 3.6f:0} km/h";

        Hud.Text(text, Context.ScreenWidth - 24 - Raylib.MeasureText(text, 30), Context.ScreenHeight - 60, 30);
    }

    /// <summary>
    /// The prints in the pocket along the bottom, small, with the key that picks each; the one
    /// in the hand is marked, and a place that is free is an empty frame. Beside them, what
    /// the camera is set to.
    /// </summary>
    private void DrawPocket()
    {
        const int size = 54;
        const int gap = 8;
        const int left = 12;
        int y = Context.ScreenHeight - 44 - size;

        for (int slot = 0; slot < Math.Max(_prints.Count, PocketSize); slot++)
        {
            int x = left + slot * (size + gap);

            if (slot >= _prints.Count)
            {
                // Dark behind the frame: on bright ground by day the frame alone is not seen
                Raylib.DrawRectangle(x - 3, y - 3, size + 6, size + 12, new Color(10, 14, 22, 90));
                Raylib.DrawRectangleLines(x - 3, y - 3, size + 6, size + 12, new Color(246, 244, 236, 110));
                continue;
            }

            Photograph print = _prints[slot];
            bool inHand = slot == _inHand;

            Raylib.DrawRectangle(x - 3, y - 3, size + 6, size + 12, inHand ? Hud.Accent : new Color(246, 244, 236, 230));

            // A render texture is stored bottom row first
            var source = new Rectangle(0f, 0f, print.Picture.Width, -print.Picture.Height);
            Raylib.DrawTexturePro(print.Picture, source, new Rectangle(x, y, size, size), Vector2.Zero, 0f, Color.White);
            Raylib.DrawRectangle(x, y, size, size, new Color(96, 90, 80, (int)(print.Cover * 255f)));

            Raylib.DrawText((slot + 1).ToString(), x + size / 2 - 3, y + size - 1, 10, Color.Black);
        }

        // To the right of a sixth print, which a print that is taken back into a full pocket makes,
        // and level with the lower half of the prints: over it is where the word under the frame stands
        KeyHints.Draw(Controls.State(_cutting, _depth, _snapping), left + (PocketSize + 1) * (size + gap) + gap, y + 34, 16);
    }

    public override string DebugReport()
        => $"[report] pieces {PieceReport()} falling {_falling.InTheAir} of {_falling.Count} cars {_cars.Report} prints {_prints.Count} (in hand {_inHand + 1}) put down {(_down != null ? "one to take back" : "none")} cut out {(_cut != null ? "one to put back" : "none")} player {_scene.Player.Position}";

    /// <summary>What the pieces in the world cost: how many, their triangles, and the memory of meshes and blocks</summary>
    private string PieceReport()
    {
        const float megabyte = 1024f * 1024f;

        long blocks = 0;
        foreach (VoxelBody body in _scene.Bodies) blocks += body.MemoryBytes;

        return $"{_scene.Bodies.Count} ({_scene.BodyTriangles / 1e6:0.0}M triangles, {_scene.BodyGpuBytes / megabyte:0} MB meshes, {blocks / megabyte:0} MB blocks)";
    }

    public override void Unload()
    {
        foreach (Photograph print in _prints) print.Dispose();
        _down?.Print.Dispose();
        _painter.Dispose();
        _scene.Dispose();
    }
}
