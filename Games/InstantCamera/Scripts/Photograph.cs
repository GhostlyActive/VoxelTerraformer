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
internal sealed partial class Photograph : IDisposable
{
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
    private readonly Dictionary<VoxelBody, CellSet> _onFrame;
    private readonly RenderTexture2D _picture;
    private bool _prepared;
    private bool _rendered;
    private bool _placed;
    private float _developed;

    /// <summary>Where the photograph was taken from</summary>
    public CameraPose Pose { get; }

    /// <summary>Tangent of half the opening of the square frame</summary>
    public float TanHalf { get; }

    /// <summary>How far into the scene the photograph reaches, in metres</summary>
    public float Depth { get; }

    /// <summary>The floors it shows along the sides of its frame, where it was taken: what <see cref="Footing"/> sets it down by</summary>
    public IReadOnlyList<Vector3> RimFloors { get; }

    private Photograph(VoxelTerrainScene scene, List<VoxelBody> pieces, Dictionary<VoxelBody, CellSet> onFrame, CameraPose pose, float tanHalf, float depth)
    {
        _scene = scene;
        _pieces = pieces;
        _onFrame = onFrame;
        Pose = pose;
        TanHalf = tanHalf;
        Depth = depth;
        RimFloors = Footing.RimFloors(pose, tanHalf, Near, depth, Footing.SolidIn(pieces));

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
    /// <paramref name="spared"/> is not in the picture: the car the photographer sits in,
    /// which the camera is held out of.
    /// </summary>
    public static Photograph Take(VoxelTerrainScene scene, Camera3D camera, float tanHalf, float depth,
        Action<VoxelBody, VoxelBody>? copied = null, VoxelBody? spared = null)
    {
        depth = Reach(scene, camera, tanHalf, depth);

        CameraPose pose = CameraPose.FromCamera(camera);
        FrustumVolume volume = FrustumVolume.FromPose(pose, tanHalf, tanHalf, Near, depth);

        var pieces = new List<VoxelBody>();
        var onFrame = new Dictionary<VoxelBody, CellSet>();

        // Where the frame cut each piece out of the picture is noted while it is copied: that
        // is where the piece will be looked at for a hold when it is put down
        var cut = new CellSet();
        if (scene.World.CopyInside(volume, "photo", PreciseReach, cut) is { } terrain)
        {
            pieces.Add(terrain);
            onFrame[terrain] = cut;
        }

        // Pieces of earlier photographs are copied in their own grids, so a photograph of a
        // photograph is as sharp as the first
        foreach (VoxelBody body in scene.Bodies)
        {
            if (body == spared) continue;

            cut = new CellSet();
            if (body.CopyInside(volume, PreciseReach, cut) is not { } copy) continue;

            pieces.Add(copy);
            onFrame[copy] = cut;
            copied?.Invoke(body, copy);
        }

        return new Photograph(scene, pieces, onFrame, pose, tanHalf, depth);
    }

    /// <summary>The voxels of one of the photograph's pieces that its frame went through, in the piece's grid; null for a body that is none of its pieces</summary>
    public CellSet? OnFrame(VoxelBody piece) => _onFrame.GetValueOrDefault(piece);

    /// <summary>
    /// A frame's worth of developing: mesh the pieces within the frame's budget, render the
    /// picture once they are all meshed, then let it come through. Call it from Update.
    /// </summary>
    public void Develop(float dt)
    {
        if (!_prepared)
        {
            if (!_scene.PrepareBodies(_pieces)) return;
            _prepared = true;
        }

        if (!_rendered)
        {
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
    /// Cuts what the photograph shows out of the world: from then on the photograph is the
    /// only place it is. For the moment the photograph was taken, while the world is still
    /// what the pieces were copied from, and with the same body spared, if one was.
    /// </summary>
    public Hole CutOut(IBodyHost host, VoxelBody? spared = null)
        => Hole.Carve(host, FrustumVolume.FromPose(Pose, TanHalf, TanHalf, Near, Depth), PreciseReach, spared);

    /// <summary>
    /// Puts the photograph down as seen from <paramref name="target"/>: whatever stood inside the
    /// frame there is cut away, except <paramref name="spared"/>, and the pieces take its place
    /// exactly as they were seen.
    /// </summary>
    public Placement Place(IBodyHost host, CameraPose target, VoxelBody? spared = null)
    {
        _placed = true;
        return Placement.Put(host, _pieces, Pose, target, TanHalf, Near, Depth, PreciseReach, spared);
    }

    /// <summary>
    /// Takes the photograph back from where <paramref name="placement"/> put it: the place is
    /// what it was, and the photograph is in the hand again, to be put down somewhere else
    /// </summary>
    public void TakeBack(Placement placement)
    {
        placement.TakeBack();
        _placed = false;

        // A piece that was let go of while it stood in the world is meshed again before the
        // photograph can be put down once more; as a rule there is none, and it is ready at once
        _prepared = false;
    }

    /// <summary>
    /// The pieces are meshed and the picture shows them: only now can the photograph be put down
    /// without waiting for the meshing in the middle of a frame
    /// </summary>
    public bool Ready => _prepared && _rendered;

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
