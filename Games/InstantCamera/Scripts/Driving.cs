using Raylib_cs;
using System.Numerics;
using VoxelEngine.Input;
using VoxelEngine.Scenes;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// The player at the wheel of a car: getting in and out, where their eye is while they drive,
/// and what the keys do. The car is one of the city's, and <see cref="Cars"/> moves it; this
/// only says what the hands and feet do and carries the player along.
///
/// The eye is behind and above the car, or on its roof. Either way the player looks around
/// with the mouse as on foot and the view turns with the car, so the instant camera works at
/// the wheel as it does anywhere: a print put down ahead is a ramp a moment later. While the
/// camera is at the eye or a print is held up, the eye is on the roof whatever the view: from
/// behind, the player's own car would be in the middle of every picture, and a print put
/// down would take its place.
/// </summary>
internal sealed class Driving
{
    /// <summary>Metres from the eye within which a car can be got into</summary>
    private const float Reach = 4.5f;

    /// <summary>Within this, a car need not be looked at to be the one that is meant</summary>
    private const float AtHand = 2.5f;

    /// <summary>From behind: metres the eye keeps to the car, and how far above its middle the point lies that it circles</summary>
    private const float BehindDistance = 7.5f;
    private const float PivotAbove = 1.5f;

    /// <summary>Metres the eye never comes closer than, and what it keeps to a wall behind it</summary>
    private const float NearestBehind = 1.2f;
    private const float WallMargin = 0.35f;

    /// <summary>Metres per second the eye moves back out once what was behind it is gone</summary>
    private const float EaseOut = 8f;

    /// <summary>From the roof: metres the eye is above it</summary>
    private const float AboveRoof = 0.45f;

    /// <summary>Radians the view looks down onto the car when the player gets in</summary>
    private const float LookDown = 0.2f;

    /// <summary>
    /// Radians a car may turn in a frame for the view to turn with it. A car that tumbles
    /// points anywhere from one frame to the next, and the view is not to be thrown about with it.
    /// </summary>
    private const float MostFollowed = 0.2f;

    private const float CentreAboveRoad = (CarModel.GridSize * 0.5f - CarModel.GroundRow) * CarModel.VoxelSize;

    private readonly VoxelTerrainScene _scene;
    private readonly Cars _cars;

    /// <summary>From the player's feet to their eye</summary>
    private readonly Vector3 _eyeAbove;

    private bool _fromBehind = true;
    private float _heading;
    private bool _headingKnown;
    private float _distance = BehindDistance;

    public Driving(VoxelTerrainScene scene, Cars cars)
    {
        _scene = scene;
        _cars = cars;
        _eyeAbove = scene.Player.CameraOnly().Position - scene.Player.Position;
    }

    /// <summary>The player is in a car, as far as they know: the car itself may just have been taken from under them</summary>
    public bool AtTheWheel { get; private set; }

    /// <summary>The car goes on its own power: there is an engine in it and a wheel that rolls</summary>
    public bool CarDrives => _cars.Driven?.Physics?.Anatomy.Drives ?? false;

    /// <summary>Metres per second along the car, negative in reverse</summary>
    public float Speed => _cars.Driven?.Physics is { } physics ? Vector3.Dot(physics.Velocity, physics.Forward) : 0f;

    public bool FromBehind => _fromBehind;

    /// <summary>The car the player would get into now: the one they look at within reach, or the one right next to them</summary>
    public Car? InReach()
    {
        Camera3D camera = _scene.Camera;
        Vector3 eye = camera.Position;
        Vector3 look = Vector3.Normalize(camera.Target - camera.Position);

        Car? best = null;
        float bestScore = float.MinValue;

        foreach (Car car in _cars.All)
        {
            Vector3 to = car.Body.Position - eye;
            float distance = to.Length();
            if (distance > Reach) continue;

            float facing = distance > 0.01f ? Vector3.Dot(to / distance, look) : 1f;
            if (facing < 0.5f && distance > AtHand) continue;

            float score = facing - distance * 0.1f;
            if (score <= bestScore) continue;

            bestScore = score;
            best = car;
        }

        return best;
    }

    /// <summary>Into the car in reach and behind its wheel. False when there is none.</summary>
    public bool GetIn()
    {
        if (InReach() is not { } car) return false;

        _cars.TakeTheWheel(car);
        AtTheWheel = true;
        _scene.Player.Seated = true;

        // Looking the way the car looks and a little down onto it; a car on its side is looked at as the player looked
        Vector3 forward = car.Physics!.Forward;
        var level = new Vector2(forward.X, forward.Z);

        if (level.LengthSquared() > 0.25f)
        {
            level = Vector2.Normalize(level);
            (float sin, float cos) = MathF.SinCos(LookDown);
            Look(new Vector3(level.X * cos, -sin, level.Y * cos));
        }

        _headingKnown = false;
        _distance = BehindDistance;
        Sit(0f, framing: false);
        return true;
    }

    /// <summary>
    /// Out of the car, which stays where it is. The player stands beside it, on the driver's
    /// side if there is room; in free flight they just stay where their eye was.
    /// </summary>
    public void GetOut()
    {
        Car? car = _cars.Driven;

        _cars.LeaveTheWheel();
        AtTheWheel = false;
        _scene.Player.Seated = false;

        if (car != null && !_scene.Godmode) StandBeside(car);
    }

    public void SwitchView()
    {
        _fromBehind = !_fromBehind;
        _distance = BehindDistance;
    }

    /// <summary>
    /// One frame at the wheel, before the scene's own step: the keys, if anybody is listened
    /// to, and the eye where it belongs, which is on the roof while the player is
    /// <paramref name="framing"/> a picture. False when the car was gone and the player is on
    /// their feet again.
    /// </summary>
    public bool Update(float dt, bool listening, bool framing)
    {
        if (!AtTheWheel) return true;

        // Cut out by a photograph, or fallen out of the world
        if (_cars.Driven == null)
        {
            GetOut();
            return false;
        }

        _cars.Controls = listening ? ReadKeys() : CarControls.None;
        Sit(dt, framing);
        return true;
    }

    private static CarControls ReadKeys()
    {
        float pedal = (Raylib.IsKeyDown(KeyboardKey.W) ? 1f : 0f) - (Raylib.IsKeyDown(KeyboardKey.S) ? 1f : 0f);
        float wheel = (Raylib.IsKeyDown(KeyboardKey.D) ? 1f : 0f) - (Raylib.IsKeyDown(KeyboardKey.A) ? 1f : 0f);

        return new CarControls(pedal, wheel, Raylib.IsKeyDown(KeyboardKey.Space));
    }

    /// <summary>Puts the player's eye where it belongs for the car as it will stand once this frame's physics has run</summary>
    private void Sit(float dt, bool framing)
    {
        Car car = _cars.Driven!;
        CarPhysics physics = car.Physics!;

        // Where the car is about to be: an eye placed by where it was would trail a frame behind, more the faster it goes
        Vector3 centre = car.Body.Position + physics.Velocity * dt;

        // The way the player looks now, not the way the last frame was drawn: getting in has just turned their head
        Camera3D camera = _scene.Player.CameraOnly();
        Vector3 look = Vector3.Normalize(camera.Target - camera.Position);
        look = Vector3.Transform(look, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Turned(physics)));

        Vector3 eye;

        if (_fromBehind && !framing)
        {
            Vector3 pivot = centre + Vector3.UnitY * PivotAbove;

            // In at once when something comes between the eye and the car, and out again slowly
            _distance = MathF.Min(FreeBehind(pivot, -look, car.Body), _distance + EaseOut * dt);
            eye = pivot - look * _distance;
        }
        else
        {
            eye = centre + Vector3.UnitY * (CarModel.Height(car.Kind) - CentreAboveRoad + AboveRoof);
        }

        _scene.Player.Teleport(eye - _eyeAbove);
        Look(look);
    }

    private void Look(Vector3 direction)
    {
        PlayerController player = _scene.Player;
        player.PointAt(player.Position + _eyeAbove + direction);
    }

    /// <summary>Radians the car has turned to the right since the last frame, for the view to turn with it; 0 while it tumbles</summary>
    private float Turned(CarPhysics physics)
    {
        Vector3 forward = physics.Forward;

        if (physics.Up.Y < 0.5f || MathF.Abs(forward.Y) > 0.7f)
        {
            _headingKnown = false;
            return 0f;
        }

        // Measured as the player's own view is: from +Z towards +X
        float heading = MathF.Atan2(forward.X, forward.Z);
        float turned = _headingKnown ? MathF.IEEERemainder(heading - _heading, MathF.Tau) : 0f;

        _heading = heading;
        _headingKnown = true;

        return MathF.Abs(turned) <= MostFollowed ? turned : 0f;
    }

    /// <summary>
    /// Metres the eye can go back from the car along <paramref name="back"/> before it is
    /// inside the ground, a building or a piece that was put down
    /// </summary>
    private float FreeBehind(Vector3 pivot, Vector3 back, VoxelBody own)
    {
        const float stride = 0.25f;

        for (float distance = stride; distance <= BehindDistance + WallMargin; distance += stride)
        {
            if (!IsSolid(pivot + back * distance, own)) continue;

            return MathF.Max(NearestBehind, distance - stride - WallMargin);
        }

        return BehindDistance;
    }

    private bool IsSolid(Vector3 point, VoxelBody own)
    {
        if (_scene.World.GetBlock((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y), (int)MathF.Floor(point.Z)) != BlockRegistry.Air) return true;

        foreach (VoxelBody body in _scene.Bodies)
            if (body != own && Footing.IsGround(body) && body.IsSolidAt(point))
                return true;

        return false;
    }

    /// <summary>
    /// On their feet next to the car: to its left, where the driver gets out, or else to its
    /// right, behind it or in front of it, on whatever ground is there. With no room anywhere
    /// around it, on top of it.
    /// </summary>
    private void StandBeside(Car car)
    {
        VoxelBody body = car.Body;
        Vector3 forward = car.Physics?.Forward ?? Vector3.UnitX;

        var level = new Vector3(forward.X, 0f, forward.Z);
        level = level.LengthSquared() > 0.01f ? Vector3.Normalize(level) : Vector3.UnitX;

        var right = new Vector3(-level.Z, 0f, level.X);
        float beside = 1.9f;
        float along = car.HalfLength + 1.2f;

        foreach (Vector3 aside in stackalloc[] { -right * beside, right * beside, -level * along, level * along })
        {
            var from = new Vector3(body.Position.X + aside.X, body.Position.Y - CentreAboveRoad - 0.5f, body.Position.Z + aside.Z);
            if (TryStand(from, 3f)) return;
        }

        if (TryStand(body.Position + Vector3.UnitY * 0.5f, 5f)) return;

        _scene.Player.Teleport(body.Position + Vector3.UnitY * 3f);
    }

    /// <summary>Stands the player at the lowest free spot from <paramref name="from"/> up to that many metres above it</summary>
    private bool TryStand(Vector3 from, float upTo)
    {
        PlayerController player = _scene.Player;

        for (float lift = 0f; lift <= upTo; lift += 0.1f)
        {
            player.Teleport(from + Vector3.UnitY * lift);
            if (!player.IsBuried(_scene.World) && !_scene.BodiesOverlap(player.Bounds)) return true;
        }

        return false;
    }
}
