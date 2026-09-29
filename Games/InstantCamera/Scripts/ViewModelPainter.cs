using Raylib_cs;
using System.Numerics;
using VoxelEngine.MathTools;

namespace Games.InstantCamera;

/// <summary>Where an object sits in view space (x right, y up, -z ahead of the eye) and how it is turned</summary>
internal readonly record struct Placement(Vector3 Position, Quaternion Rotation)
{
    public static readonly Placement Identity = new(Vector3.Zero, Quaternion.Identity);

    /// <summary>A point in the object's own frame, in view space</summary>
    public Vector3 Apply(Vector3 local) => Position + Vector3.Transform(local, Rotation);

    /// <summary>Part of the way from <paramref name="from"/> to <paramref name="to"/></summary>
    public static Placement Lerp(Placement from, Placement to, float t)
        => new(Vector3.Lerp(from.Position, to.Position, t), Quaternion.Slerp(from.Rotation, to.Rotation, t));

    public Placement Moved(Vector3 offset) => this with { Position = Position + offset };
}

/// <summary>
/// Draws what the player holds in first person: shaded boxes and flat quads placed in view
/// space. Everything goes through a shader that squeezes its depth into the front thousandth of
/// the depth range, so what the player holds is always in front of the world, even with their
/// nose against a wall, while its parts still hide each other correctly.
/// </summary>
internal sealed class ViewModelPainter : IDisposable
{
    private const string FragmentSource = @"#version 330
in vec2 fragTexCoord;
in vec4 fragColor;
uniform sampler2D texture0;
uniform vec4 colDiffuse;
out vec4 finalColor;

void main()
{
    finalColor = texture(texture0, fragTexCoord) * colDiffuse * fragColor;
    gl_FragDepth = gl_FragCoord.z * 0.001;
}";

    /// <summary>Light for the held things, fixed to the view: from above, a little left and behind the player</summary>
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.35f, 0.85f, 0.4f));

    // Faces of a unit box as normal and four corners, counter-clockwise seen from outside
    private static readonly (Vector3 Normal, Vector3[] Corners)[] Faces =
    {
        (Vector3.UnitY, new Vector3[] { new(0, 1, 1), new(1, 1, 1), new(1, 1, 0), new(0, 1, 0) }),
        (-Vector3.UnitY, new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1) }),
        (Vector3.UnitX, new Vector3[] { new(1, 0, 0), new(1, 1, 0), new(1, 1, 1), new(1, 0, 1) }),
        (-Vector3.UnitX, new Vector3[] { new(0, 0, 1), new(0, 1, 1), new(0, 1, 0), new(0, 0, 0) }),
        (Vector3.UnitZ, new Vector3[] { new(1, 0, 1), new(1, 1, 1), new(0, 1, 1), new(0, 0, 1) }),
        (-Vector3.UnitZ, new Vector3[] { new(0, 0, 0), new(0, 1, 0), new(1, 1, 0), new(1, 0, 0) }),
    };

    private readonly Shader _shader = Raylib.LoadShaderFromMemory(null, FragmentSource);
    private CameraPose _eye;

    /// <summary>Starts drawing held things for the eye at <paramref name="eye"/>; call inside BeginMode3D, after the world</summary>
    public void Begin(CameraPose eye)
    {
        _eye = eye;
        Rlgl.DrawRenderBatchActive();
        Raylib.BeginShaderMode(_shader);
        Rlgl.DisableBackfaceCulling(); // the depth test sorts the faces; no winding to get wrong
    }

    /// <summary>Everything drawn from here on lies over the rest, in order: overlays such as the viewfinder mask</summary>
    public void BeginOverlay()
    {
        Rlgl.DrawRenderBatchActive();
        Rlgl.DisableDepthTest();
    }

    public void End()
    {
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableDepthTest();
        Rlgl.EnableBackfaceCulling();
        Raylib.EndShaderMode();
    }

    /// <summary>A box from <paramref name="min"/> to <paramref name="max"/> in the frame of <paramref name="placement"/>, each face shaded by the view light</summary>
    public void Box(in Placement placement, Vector3 min, Vector3 max, Color color)
    {
        Vector3 size = max - min;

        Rlgl.SetTexture(0);
        Rlgl.Begin(DrawMode.Quads);

        foreach ((Vector3 normal, Vector3[] corners) in Faces)
        {
            float facing = Vector3.Dot(Vector3.Transform(normal, placement.Rotation), Light);
            float shade = 0.5f + 0.5f * MathF.Max(0f, facing);
            Rlgl.Color4ub((byte)(color.R * shade), (byte)(color.G * shade), (byte)(color.B * shade), color.A);

            foreach (Vector3 corner in corners)
                Vertex(placement.Apply(min + corner * size));
        }

        Rlgl.End();
    }

    /// <summary>
    /// A flat rectangle facing +z in the frame of <paramref name="placement"/>, lying at depth
    /// <paramref name="z"/>. With a texture it shows a render texture, stored bottom row first.
    /// </summary>
    public void Quad(in Placement placement, float left, float right, float bottom, float top, float z, Color tint, uint texture = 0)
    {
        if (tint.A == 0) return;

        Rlgl.SetTexture(texture);
        Rlgl.Begin(DrawMode.Quads);
        Rlgl.Color4ub(tint.R, tint.G, tint.B, tint.A);

        Rlgl.TexCoord2f(0f, 0f);
        Vertex(placement.Apply(new Vector3(left, bottom, z)));
        Rlgl.TexCoord2f(1f, 0f);
        Vertex(placement.Apply(new Vector3(right, bottom, z)));
        Rlgl.TexCoord2f(1f, 1f);
        Vertex(placement.Apply(new Vector3(right, top, z)));
        Rlgl.TexCoord2f(0f, 1f);
        Vertex(placement.Apply(new Vector3(left, top, z)));

        Rlgl.End();
        Rlgl.SetTexture(0);
    }

    private void Vertex(Vector3 view)
    {
        Vector3 world = _eye.ToWorld(view);
        Rlgl.Vertex3f(world.X, world.Y, world.Z);
    }

    public void Dispose() => Raylib.UnloadShader(_shader);
}
