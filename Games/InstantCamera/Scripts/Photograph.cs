using Raylib_cs;
using System.Numerics;
using VoxelEngine.MathTools;
using VoxelEngine.Scenes;
using VoxelEngine.World;

namespace Games.InstantCamera;

/// <summary>
/// A photograph in hand: the pieces of the world that were inside the frame, kept where they
/// stood, the pose they were seen from, and a picture of exactly those pieces. Putting it down
/// moves every piece by the rigid motion from that pose to the new one. Each piece keeps its own
/// grid and turns as a whole, so nothing is ever resampled into the world's grid, whatever the
/// angle.
///
/// The picture is rendered from the pieces themselves against an empty sky, not read off the
/// screen: what is on the print is what will be put down, and nothing beyond the photograph's
/// depth. It develops like instant film while the pieces are meshed in the background, which is
/// also why putting it down costs no meshing.
/// </summary>
internal sealed class Photograph : IDisposable
{
    /// <summary>
    /// What putting a photograph down did: the turn it gave its pieces, the pieces themselves,
    /// now standing in the world, and the bodies that were in its way and lost something to it
    /// </summary>
    public readonly record struct Placement(Quaternion Rotation, IReadOnlyList<VoxelBody> Pieces, IReadOnlyList<VoxelBody> Cut);

    /// <summary>Metres from the eye at which the photograph starts, so the frame never cuts through the head</summary>
    public const float Near = 0.3f;

    /// <summary>
    /// Metres from the eye within which the frame cuts through blocks at sub-voxel precision.
    /// Further out a block is a few pixels on screen and goes whole to one side; cut finely, the
    /// faces of a deep photograph alone would come to millions of triangles.
    /// </summary>
    private const float PreciseReach = 50f;

    private const int PictureSize = 1024;

    /// <summary>Seconds the print takes to develop once its picture is rendered</summary>
    private const float DevelopSeconds = 1.2f;

    private readonly VoxelTerrainScene _scene;
    private readonly List<VoxelBody> _pieces;
    private readonly RenderTexture2D _picture;
    private bool _rendered;
    private bool _placed;
    private float _developed;

    /// <summary>Where the photograph was taken from</summary>
    public CameraPose Pose { get; }

    /// <summary>Tangent of half the opening of the square frame</summary>
    public float TanHalf { get; }

    /// <summary>How far into the scene the photograph reaches, in metres</summary>
    public float Depth { get; }

    private Photograph(VoxelTerrainScene scene, List<VoxelBody> pieces, CameraPose pose, float tanHalf, float depth)
    {
        _scene = scene;
        _pieces = pieces;
        Pose = pose;
        TanHalf = tanHalf;
        Depth = depth;

        _picture = Raylib.LoadRenderTexture(PictureSize, PictureSize);
        Raylib.SetTextureFilter(_picture.Texture, TextureFilter.Bilinear);
    }

    /// <summary>
    /// How deep a photograph through this frame can reach, at most <paramref name="wanted"/>
    /// metres. The corners of its far end have to lie inside the loaded world, or the picture
    /// would end in a ragged edge of chunks that are not there yet; and the terrain it holds has
    /// to fit the largest grid a body can have, which a wide field of view reaches first.
    /// </summary>
    public static float Reach(VoxelTerrainScene scene, Camera3D camera, float tanHalf, float wanted)
    {
        float cornerReach = MathF.Sqrt(1f + 2f * tanHalf * tanHalf);
        float loaded = (scene.World.LoadRadius - 1) * Chunk.Size;
        float depth = MathF.Min(wanted, loaded / cornerReach);

        BoundingBox bounds = FrustumVolume.FromPose(CameraPose.FromCamera(camera), tanHalf, tanHalf, Near, depth).Bounds;
        float height = MathF.Min(bounds.Max.Y, scene.World.Height) - MathF.Max(bounds.Min.Y, 0f);
        float extent = MathF.Max(height, MathF.Max(bounds.Max.X - bounds.Min.X, bounds.Max.Z - bounds.Min.Z));

        // The grid is made of whole sub-chunks, which can add one at either end
        const float largest = VoxelBody.MaxSize - 2 * VoxelBody.ChunkSize;
        return extent > largest ? depth * largest / extent : depth;
    }

    /// <summary>
    /// Photographs what the camera sees through a square frame, up to <paramref name="depth"/>
    /// metres or as far as <see cref="Reach"/> allows. <paramref name="copied"/> hears of every
    /// body the photograph took a copy of, with the body and its copy.
    /// </summary>
    public static Photograph Take(VoxelTerrainScene scene, Camera3D camera, float tanHalf, float depth, Action<VoxelBody, VoxelBody>? copied = null)
    {
        depth = Reach(scene, camera, tanHalf, depth);

        CameraPose pose = CameraPose.FromCamera(camera);
        FrustumVolume volume = FrustumVolume.FromPose(pose, tanHalf, tanHalf, Near, depth);

        var pieces = new List<VoxelBody>();
        if (scene.World.CopyInside(volume, "photo", PreciseReach) is { } terrain) pieces.Add(terrain);

        // Pieces of earlier photographs are copied in their own grids, so a photograph of a
        // photograph is as sharp as the first
        foreach (VoxelBody body in scene.Bodies)
        {
            if (body.CopyInside(volume, PreciseReach) is not { } copy) continue;

            pieces.Add(copy);
            copied?.Invoke(body, copy);
        }

        return new Photograph(scene, pieces, pose, tanHalf, depth);
    }

    /// <summary>
    /// A frame's worth of developing: mesh the pieces within the frame's budget, render the
    /// picture once they are all meshed, then let it come through. Call it from Update.
    /// </summary>
    public void Develop(float dt)
    {
        if (!_rendered)
        {
            if (!_scene.PrepareBodies(_pieces)) return;

            _scene.RenderBodies(_picture, PictureCamera(), _pieces);
            _rendered = true;
        }

        _developed = MathF.Min(1f, _developed + dt / DevelopSeconds);
    }

    /// <summary>The camera the photograph was taken with: square, and exactly as wide as the frame</summary>
    private Camera3D PictureCamera() => new()
    {
        Position = Pose.Position,
        Target = Pose.Position + Pose.Forward,
        Up = Pose.Up,
        FovY = 2f * MathF.Atan(TanHalf) * 180f / MathF.PI,
        Projection = CameraProjection.Perspective,
    };

    /// <summary>
    /// Puts the photograph down as seen from <paramref name="target"/>: whatever stood inside the
    /// frame there is cut away, and the pieces take its place exactly as they were seen.
    /// </summary>
    public Placement Place(CameraPose target)
    {
        FrustumVolume volume = FrustumVolume.FromPose(target, TanHalf, TanHalf, Near, Depth);
        var cut = new List<VoxelBody>();

        _scene.World.CarveInside(volume, PreciseReach);
        foreach (VoxelBody body in _scene.Bodies.ToList())
        {
            if (body.CarveInside(volume, PreciseReach) == 0) continue;

            cut.Add(body);
            if (body.IsEmpty) _scene.RemoveBody(body);
        }

        // The meshes are in each piece's own frame, so moving a piece leaves them valid
        (Quaternion rotation, Vector3 translation) = CameraPose.Between(Pose, target);
        foreach (VoxelBody piece in _pieces)
        {
            piece.Position = Vector3.Transform(piece.Position, rotation) + translation;
            piece.Orientation = Quaternion.Normalize(rotation * piece.Orientation);
            _scene.AddBody(piece);
        }

        _placed = true;
        return new Placement(rotation, _pieces, cut);
    }

    /// <summary>
    /// The pieces are meshed and the picture shows them: only now can the photograph be put down
    /// without waiting for the meshing in the middle of a frame
    /// </summary>
    public bool Ready => _rendered;

    /// <summary>The picture, rendered from the pieces; a render texture, so stored bottom row first</summary>
    public Texture2D Picture => _picture.Texture;

    /// <summary>How much of the undeveloped film still covers the picture, 1 to 0: it clears slowly, then all at once</summary>
    public float Cover => _rendered ? 1f - _developed * _developed * (3f - 2f * _developed) : 1f;

    /// <summary>Releases the picture, and the pieces' meshes if the photograph was never put down</summary>
    public void Dispose()
    {
        if (!_placed)
            foreach (VoxelBody piece in _pieces)
                _scene.RemoveBody(piece);

        Raylib.UnloadRenderTexture(_picture);
    }
}
