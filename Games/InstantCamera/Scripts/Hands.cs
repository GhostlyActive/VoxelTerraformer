using Raylib_cs;
using System.Numerics;
using VoxelEngine.MathTools;

namespace Games.InstantCamera;

/// <summary>
/// What the player holds in first person: the instant camera on the right, the print on the left,
/// and the moves between them. Raising the camera ends in the viewfinder; raising the print ends
/// with it exactly over the part of the view it would replace. Whichever is raised, the other
/// gets out of its way. This class only animates and draws; when to shoot or put a print down is
/// the game's call, and the prints are the game's to keep and to release.
/// </summary>
internal sealed class Hands
{
    private const float CameraSeconds = 0.3f;
    private const float PrintSeconds = 0.28f;
    private const float ArriveSeconds = 0.45f;
    private const float FlashSeconds = 0.25f;
    private const float FadeSeconds = 0.4f;

    /// <summary>How far in front of the eye the raised print is held; its picture fits the frame exactly there</summary>
    public const float RaisedDistance = 0.15f;

    /// <summary>Distance of the viewfinder mask, the flash and anything else laid over the view</summary>
    private const float OverlayDistance = 0.11f;

    private static readonly Placement CameraLowered =
        new(new Vector3(0.22f, -0.15f, -0.52f), Quaternion.CreateFromYawPitchRoll(0.35f, 0.14f, 0.04f));

    private static readonly Placement CameraAtEye = new(new Vector3(0f, -0.01f, -0.14f), Quaternion.Identity);

    private static readonly Placement PrintLowered =
        new(new Vector3(-0.2f, -0.12f, -0.46f), Quaternion.CreateFromYawPitchRoll(0.3f, -0.45f, 0.06f));

    private float _cameraUp;
    private float _printUp;
    private float _arrive = 1f;
    private float _flash;
    private float _walk;
    private float _walkPhase;

    private Photograph? _fading;
    private Quaternion _fadingHeld;
    private float _fade;

    /// <summary>The camera is at the eye: the viewfinder is all the player sees</summary>
    public bool CameraUp => _cameraUp >= 1f;

    /// <summary>The print has arrived in the middle of the view</summary>
    public bool PrintUp => _printUp >= 1f;

    /// <summary>One frame of animation towards where camera and print are wanted</summary>
    public void Update(float dt, bool cameraToEye, bool printUp, float walkSpeed, bool grounded)
    {
        _cameraUp = Approach(_cameraUp, cameraToEye ? 1f : 0f, dt / CameraSeconds);
        _printUp = Approach(_printUp, printUp ? 1f : 0f, dt / PrintSeconds);
        _arrive = MathF.Min(1f, _arrive + dt / ArriveSeconds);
        _flash = MathF.Max(0f, _flash - dt / FlashSeconds);

        if (_fading != null)
        {
            _fade -= dt / FadeSeconds;
            if (_fade <= 0f) _fading = null;
        }

        float walking = grounded ? Math.Clamp(walkSpeed / 7f, 0f, 1.3f) : 0f;
        _walk += (walking - _walk) * MathF.Min(1f, dt * 8f);
        _walkPhase += dt * walkSpeed * 1.7f;
    }

    /// <summary>The shutter went: flash, and a fresh print comes up into the left hand</summary>
    public void Shot()
    {
        _flash = 1f;
        Changed();
    }

    /// <summary>Another print is in the left hand: it comes up from below, as a fresh one does</summary>
    public void Changed()
    {
        _arrive = 0f;
        _printUp = 0f;
    }

    /// <summary>
    /// The raised print was put down: it stays where it was held and dissolves into the world
    /// that now matches it
    /// </summary>
    public void Placed(Photograph print, Quaternion held)
    {
        _fading = print;
        _fadingHeld = held;
        _fade = 1f;
        _printUp = 0f;
    }

    /// <summary>A print is about to be released: if it still dissolves where it was held, it is gone at once</summary>
    public void Gone(Photograph print)
    {
        if (_fading == print) _fading = null;
    }

    /// <summary>A print that was put down is in the hand again: it no longer dissolves where it was held</summary>
    public void Returned(Photograph print)
    {
        if (_fading == print) _fading = null;
        Changed();
    }

    /// <summary>
    /// Draws camera and print for the eye at <paramref name="eye"/>. <paramref name="held"/> is
    /// how the raised print is turned against the view: rolled by the player, and straightened
    /// to where it would be put down. <paramref name="frameTanHalf"/> is the viewfinder's
    /// opening, <paramref name="fovY"/> and <paramref name="aspect"/> those of the view, so the
    /// viewfinder mask covers all of it. With <paramref name="cutting"/> the marks of the
    /// frame are red: what is inside them will be gone from the world.
    /// </summary>
    public void Draw(ViewModelPainter painter, CameraPose eye, Photograph? print, Quaternion held,
        float frameTanHalf, float fovY, float aspect, bool cutting)
    {
        painter.Begin(eye);

        var bob = new Vector3(MathF.Sin(_walkPhase) * 0.006f, -MathF.Abs(MathF.Cos(_walkPhase)) * 0.012f, 0f) * _walk;

        // Past this the camera is at the face and the viewfinder mask has closed over it
        if (_cameraUp < 0.9f)
        {
            float up = Ease(_cameraUp);

            // The camera goes down out of the way while the print is up, which needs the view to itself
            Vector3 lowered = bob + new Vector3(0.05f, -0.32f, 0f) * Ease(_printUp);
            Placement camera = Placement.Lerp(CameraLowered.Moved(lowered), CameraAtEye, up)
                .Moved(new Vector3(0f, MathF.Sin(up * MathF.PI) * 0.05f, 0f)); // up through the middle, not straight across

            CameraModel.Draw(painter, camera);
        }

        if (print != null)
        {
            float half = print.TanHalf * RaisedDistance;
            float up = Ease(_printUp);

            // A new print comes up from below, and the held one goes down while the camera is
            // at the eye, or it would show in the viewfinder. A raised print must not bob, or it
            // would not fit the frame.
            float away = (1f - Ease(_arrive)) * 0.3f + Ease(_cameraUp) * 0.4f;
            Placement lowered = PrintLowered.Moved(bob * (1f - up) - Vector3.UnitY * away);
            Placement placement = Placement.Lerp(lowered, Raised(held), up);

            PrintModel.Draw(painter, placement, print, half, 1f);
        }

        if (_fading != null)
            PrintModel.Draw(painter, Raised(_fadingHeld), _fading, _fading.TanHalf * RaisedDistance, Ease(_fade));

        painter.BeginOverlay();

        float mask = SmoothStep(0.55f, 0.95f, _cameraUp);
        if (mask > 0f) DrawViewfinder(painter, mask, frameTanHalf, fovY, aspect, cutting);

        if (_flash > 0f)
        {
            (float halfWidth, float halfHeight) = ViewHalfSize(fovY, aspect);
            painter.Quad(Placement.Identity, -halfWidth, halfWidth, -halfHeight, halfHeight, -OverlayDistance,
                new Color(255, 255, 255, (int)(Ease(_flash) * 200f)));
        }

        painter.End();
    }

    /// <summary>
    /// The print held up in front of the eye, turned about the eye: in the middle of the view
    /// when it is held as the player looks, and off to where it will go when it was straightened
    /// </summary>
    private static Placement Raised(Quaternion held)
        => new(Vector3.Transform(new Vector3(0f, 0f, -RaisedDistance), held), held);

    /// <summary>Dark all round the square frame, and marks at its corners: white, or red while the camera cuts out</summary>
    private static void DrawViewfinder(ViewModelPainter painter, float strength, float frameTanHalf, float fovY, float aspect, bool cutting)
    {
        (float halfWidth, float halfHeight) = ViewHalfSize(fovY, aspect);
        float frame = frameTanHalf * OverlayDistance;
        const float z = -OverlayDistance;

        var dark = new Color(8, 9, 12, (int)(strength * 225f));
        painter.Quad(Placement.Identity, -halfWidth, halfWidth, frame, halfHeight, z, dark);
        painter.Quad(Placement.Identity, -halfWidth, halfWidth, -halfHeight, -frame, z, dark);
        painter.Quad(Placement.Identity, -halfWidth, -frame, -frame, frame, z, dark);
        painter.Quad(Placement.Identity, frame, halfWidth, -frame, frame, z, dark);

        var mark = cutting ? new Color(255, 92, 64, (int)(strength * 235f)) : new Color(255, 255, 255, (int)(strength * 220f));
        float arm = frame * 0.16f;
        float thick = frame * 0.012f;
        foreach ((float sx, float sy) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            float x = sx * frame;
            float y = sy * frame;
            painter.Quad(Placement.Identity, MathF.Min(x, x - sx * arm), MathF.Max(x, x - sx * arm), MathF.Min(y, y - sy * thick), MathF.Max(y, y - sy * thick), z, mark);
            painter.Quad(Placement.Identity, MathF.Min(x, x - sx * thick), MathF.Max(x, x - sx * thick), MathF.Min(y, y - sy * arm), MathF.Max(y, y - sy * arm), z, mark);
        }
    }

    /// <summary>Half the view's width and height at the overlay distance, with a margin so nothing peeks past the edge</summary>
    private static (float HalfWidth, float HalfHeight) ViewHalfSize(float fovY, float aspect)
    {
        float halfHeight = MathF.Tan(fovY * 0.5f * MathF.PI / 180f) * OverlayDistance * 1.1f;
        return (halfHeight * aspect, halfHeight);
    }

    private static float Approach(float value, float target, float step)
        => value < target ? MathF.Min(target, value + step) : MathF.Max(target, value - step);

    private static float Ease(float t) => t * t * (3f - 2f * t);

    private static float SmoothStep(float from, float to, float value) => Ease(Math.Clamp((value - from) / (to - from), 0f, 1f));
}
