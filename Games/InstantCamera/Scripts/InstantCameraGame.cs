using Raylib_cs;
using System.Numerics;
using VoxelEngine.Audio;
using VoxelEngine.Core;
using VoxelEngine.Input;
using VoxelEngine.MathTools;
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
/// </summary>
[GameDefinition("InstantCamera", "Instant Camera", "Photograph a piece of the world and put it down somewhere else")]
public sealed class InstantCameraGame : Game
{
    /// <summary>Side of the square viewfinder as a share of the screen height</summary>
    private const float FrameShare = 0.62f;

    /// <summary>Radians per second the raised print turns while Q or E is held</summary>
    private const float RollSpeed = 1.4f;

    private const float MinDepth = 4f;
    private const float MaxDepth = 96f;

    private VoxelTerrainScene _scene = null!;
    private ViewModelPainter _painter = null!;
    private readonly Hands _hands = new();

    private Photograph? _photo;
    private bool _aiming;
    private bool _shootWhenUp;
    private bool _printRaised;
    private float _roll;
    private float _depth = 40f;
    private Vector3 _lastPosition;

    public override Camera3D Camera => _scene.Camera;

    public override IReadOnlyList<string> ControlHints => new[]
    {
        "WASD + mouse: walk and look, Shift sprints, Space jumps, hold it for the jetpack",
        "Hold LMB: raise the camera to the eye and aim | let go: take the photograph",
        "RMB: raise the print, RMB again: lower it | LMB while raised: put it down | Q/E: turn it",
        "Wheel, or two fingers on a trackpad: how deep the photograph reaches, 4 to 96 m",
        "V: voxel mode | G: godmode | M: tuning | F3: debug",
        "K: record to the desktop | ESC settings: video size, in-game text",
    };

    public override void Load()
    {
        var materials = new GalleryMaterials(
            Plinth: BlockRegistry.Register("gallery.plinth", new Color(158, 154, 146, 255)),
            Marble: BlockRegistry.Register("gallery.marble", new Color(236, 232, 222, 255)),
            Brick: BlockRegistry.Register("gallery.brick", new Color(168, 74, 56, 255)),
            Gold: BlockRegistry.Register("gallery.gold", new Color(232, 184, 64, 255)),
            Wood: BlockRegistry.Register("gallery.wood", new Color(112, 80, 52, 255)),
            Leaves: BlockRegistry.Register("gallery.leaves", new Color(72, 138, 62, 255)));

        var gallery = new GalleryGenerator(materials);

        _scene = new VoxelTerrainScene(Context, new VoxelTerrainOptions
        {
            SaveSlot = "instant-camera",
            Generator = gallery,
            Spawn = new Vector3(0.5f, GalleryGenerator.GroundHeight + 1, 0.5f),
            Mode = TerrainMode.Blocks,
            AllowEditing = false,
            RunDayNight = false,
            SunAngleDegrees = 55f, // low enough that the shapes throw light and shade at each other
            Jetpack = true,
            Godmode = true,
        });

        // Pieces lie at any angle and meet the ground in small ledges: walk up those instead of
        // jumping at every one. A whole block still takes a jump.
        _scene.Player.StepHeight = 0.55f;

        // Start facing the exhibit the sun lights from behind the player, not into the light
        _scene.DayNight.Update(0f);
        var light = new Vector2(_scene.DayNight.SunDirection.X, _scene.DayNight.SunDirection.Z);
        Vector3 facing = gallery.PlinthTops.MaxBy(top => Vector2.Dot(new Vector2(top.X, top.Z), light));
        _scene.Player.PointAt(facing + Vector3.UnitY * 3f);
        _lastPosition = _scene.Player.Position;

        _painter = new ViewModelPainter();

        Context.Audio.Define("shutter", new SfxShape(0.09f, 2400f, 700f, 0.85f, 28f));
        Context.Audio.Define("place", new SfxShape(0.5f, 180f, 760f, 0.35f, 3.5f));
    }

    public override void Update(float dt)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.V)) _scene.CycleMode();
        if (Raylib.IsKeyPressed(KeyboardKey.G)) ToggleGodmode();

        bool leftPressed = Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool leftDown = Raylib.IsMouseButtonDown(MouseButton.Left);
        bool rightPressed = Raylib.IsMouseButtonPressed(MouseButton.Right);

        // A click raises the print and the next lowers it: holding one button while clicking the
        // other does not work on a trackpad
        if (_photo == null) _printRaised = false;
        else if (rightPressed && !_aiming) _printRaised = !_printRaised;

        bool place = false;

        if (_printRaised)
        {
            float turn = (Raylib.IsKeyDown(KeyboardKey.Q) ? 1f : 0f) - (Raylib.IsKeyDown(KeyboardKey.E) ? 1f : 0f);
            _roll += turn * RollSpeed * dt;

            place = leftPressed && _hands.PrintUp;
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

            float wheel = Raylib.GetMouseWheelMove();
            if (wheel != 0f)
            {
                _depth = Math.Clamp(_depth + wheel * 2f, MinDepth, MaxDepth);
                Context.ShowStatus($"Photo depth {_depth:0} m"); // the status line shows even without the in-game readouts
            }
        }

        _scene.ShowDebugGeometry = Context.DebugOverlay;
        _scene.Update(dt);

        Vector3 position = _scene.Player.Position;
        float walked = new Vector2(position.X - _lastPosition.X, position.Z - _lastPosition.Z).Length();
        _lastPosition = position;
        _hands.Update(dt, _aiming, _printRaised, dt > 0f ? walked / dt : 0f, _scene.Player.IsGrounded && !_scene.Godmode);

        // After the scene's step, so the photograph and the print go with this frame's camera
        if (place) PlacePhoto();
        if (_aiming && _shootWhenUp && _hands.CameraUp) TakePhoto();

        _photo?.Develop(dt);
    }

    public override void UpdateAlways() => _scene.PumpMeshUploads();

    public override void DrawBackground() => _scene.DrawBackground();

    public override void DrawWorld()
    {
        _scene.Draw();

        _hands.Draw(_painter, CameraPose.FromCamera(_scene.Camera), _photo, _roll, TanHalf(),
            _scene.Camera.FovY, Context.ScreenWidth / (float)Context.ScreenHeight);
    }

    private void TakePhoto()
    {
        _photo?.Dispose();
        _photo = Photograph.Take(_scene, _scene.Camera, TanHalf(), _depth);
        _aiming = false;
        _roll = 0f;

        _hands.Shot();
        Context.Audio.Play("shutter", 0.7f, 1f);
    }

    private void PlacePhoto()
    {
        _photo!.Place(CameraPose.FromCamera(_scene.Camera, _roll));
        _hands.Placed(_photo, _roll);
        _photo = null;
        _printRaised = false;
        _roll = 0f;

        FreePlayer();
        Context.Audio.Play("place", 0.6f, 1f);
    }

    /// <summary>
    /// A piece put down around the player would hold them in place: lift them out on top of it.
    /// Past a few metres of rock they stay where they are, and the collision lets them walk out.
    /// </summary>
    private void FreePlayer()
    {
        if (_scene.Godmode) return;

        PlayerController player = _scene.Player;
        Vector3 start = player.Position;

        for (int step = 1; step <= 60 && _scene.BodiesOverlap(player.Bounds); step++)
            player.Teleport(start + Vector3.UnitY * (step * 0.1f));

        if (_scene.BodiesOverlap(player.Bounds)) player.Teleport(start);
    }

    /// <summary>The square frame's opening, from the camera's vertical field of view</summary>
    private float TanHalf() => MathF.Tan(_scene.Camera.FovY * 0.5f * MathF.PI / 180f) * FrameShare;

    private void ToggleGodmode()
    {
        _scene.Godmode = !_scene.Godmode;
        Context.ShowStatus(_scene.Godmode ? "Godmode on: fly with WASD, Space up, Ctrl down" : "Godmode off");
    }

    public override void DrawHud()
    {
        Hud.Text("Hold LMB aim, let go to shoot | RMB raise or lower the print, LMB put it down, Q/E turn it | Wheel depth", 10, 40, 20, Color.Black);
        Hud.Text("V mode | G godmode | Space jetpack | K record | F3 debug | M tuning | ESC menu", 10, 65, 20, Color.Black);

        if (Context.DebugOverlay)
            Hud.Text($"Pieces {_scene.Bodies.Count} | Photo {(_photo != null ? $"{_photo.Depth:0} m" : "none")}", 10, 90, 20, Color.DarkBlue);

        // Looking through the viewfinder, the frame is the aim; otherwise the crosshair is
        if (_hands.CameraUp)
        {
            float frameBottom = Context.ScreenHeight * (0.5f + FrameShare * 0.5f);
            Hud.Centered($"depth {_depth:0} m", Context.ScreenWidth / 2, (int)frameBottom + 10, 16);
        }
        else if (!_printRaised)
        {
            Hud.Crosshair(Context.ScreenWidth, Context.ScreenHeight);
        }

        ModeTransition? wave = _scene.Transition;
        ModeIndicator.Draw(Context.ScreenWidth / 2, Context.ScreenHeight - 74, _scene.Mode, _scene.SinceModeSwitch,
            wave?.Progress01(_scene.FogEnd) ?? 1f, wave != null && wave.Remeshes, "V");
    }

    public override string DebugReport()
        => $"[report] pieces {_scene.Bodies.Count} photo {(_photo != null ? "held" : "none")} player {_scene.Player.Position}";

    public override void Unload()
    {
        _photo?.Dispose();
        _hands.Dispose();
        _painter.Dispose();
        _scene.Dispose();
    }
}
