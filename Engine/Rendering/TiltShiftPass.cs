using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace VoxelEngine.Rendering;

/// <summary>
/// Tilt-shift as a post effect: a horizontal band of the frame stays sharp, everything above and
/// below it blurs, and the colours get a little stronger. A landscape seen from above then reads
/// as a model on a table. It runs on the finished scene before the readouts are drawn, so text
/// and menus stay sharp.
/// </summary>
public sealed class TiltShiftPass
{
    private const string FragmentSource = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform vec2 blurStep;     // one pixel along the direction of this pass
uniform float focus;       // centre of the sharp band, 0 at the top of the frame and 1 at the bottom
uniform float halfBand;    // half the height of the sharp band, same units
uniform float maxRadius;   // blur radius in pixels once the blur is at full strength
uniform float saturation;  // 1 leaves the colours alone
out vec4 finalColor;

// Distance past the band's edge at which the blur reaches full strength
const float RAMP = 0.35;

// 17 taps whose spacing grows with the radius. The Gaussian weights stay the same at every
// radius, and a radius of zero samples one texel 17 times, which leaves the pixel sharp.
const int TAPS = 8;
const float SIGMA = 3.2;

void main()
{
    // Both passes draw a flipped render texture, so v runs from 1 at the top down to 0
    float fromTop = 1.0 - fragTexCoord.y;
    float strength = smoothstep(halfBand, halfBand + RAMP, abs(fromTop - focus));
    vec2 spacing = blurStep * (strength * maxRadius / float(TAPS));

    vec3 sum = texture(texture0, fragTexCoord).rgb;
    float weights = 1.0;
    for (int i = 1; i <= TAPS; i++)
    {
        float weight = exp(-0.5 * (float(i) * float(i)) / (SIGMA * SIGMA));
        sum += (texture(texture0, fragTexCoord + spacing * float(i)).rgb +
                texture(texture0, fragTexCoord - spacing * float(i)).rgb) * weight;
        weights += 2.0 * weight;
    }

    vec3 color = sum / weights;
    float luma = dot(color, vec3(0.299, 0.587, 0.114));
    color = clamp(mix(vec3(luma), color, saturation), 0.0, 1.0);

    // Opaque on purpose: particles and clouds leave the framebuffer's alpha below 1, and a
    // translucent result would let the sharp frame underneath show through the blur
    finalColor = vec4(color, 1.0);
}";

    private const uint ReadFramebuffer = 0x8CA8;  // GL_READ_FRAMEBUFFER
    private const uint DrawFramebuffer = 0x8CA9;  // GL_DRAW_FRAMEBUFFER
    private const int ColorBufferBit = 0x4000;    // GL_COLOR_BUFFER_BIT

    /// <summary>Blur radius in pixels per unit of strength, as a share of the frame height</summary>
    private const float RadiusPerStrength = 0.012f;

    // Raylib-cs 7.0.2 declares rlBlitFramebuffer without its parameters, so the native function
    // is bound here with the signature raylib 5.5 actually has
    [DllImport(Raylib.NativeLibName, EntryPoint = "rlBlitFramebuffer", CallingConvention = CallingConvention.Cdecl)]
    private static extern void BlitFramebuffer(int sourceX, int sourceY, int sourceWidth, int sourceHeight,
        int targetX, int targetY, int targetWidth, int targetHeight, int bufferMask);

    private readonly Shader _shader;
    private readonly int _locBlurStep;
    private readonly int _locFocus;
    private readonly int _locHalfBand;
    private readonly int _locMaxRadius;
    private readonly int _locSaturation;

    private RenderTexture2D _scene;
    private RenderTexture2D _horizontal;
    private int _width;
    private int _height;

    public TiltShiftPass()
    {
        _shader = Raylib.LoadShaderFromMemory(null, FragmentSource);
        _locBlurStep = Raylib.GetShaderLocation(_shader, "blurStep");
        _locFocus = Raylib.GetShaderLocation(_shader, "focus");
        _locHalfBand = Raylib.GetShaderLocation(_shader, "halfBand");
        _locMaxRadius = Raylib.GetShaderLocation(_shader, "maxRadius");
        _locSaturation = Raylib.GetShaderLocation(_shader, "saturation");
    }

    /// <summary>
    /// Blurs what has been drawn so far this frame. <paramref name="focus"/> is the centre of the
    /// sharp band (0 top, 1 bottom), <paramref name="band"/> its height as a share of the frame,
    /// <paramref name="strength"/> scales the blur (1 is about 1 % of the frame height) and
    /// <paramref name="saturation"/> scales the colours (1 leaves them alone).
    /// </summary>
    public void Apply(float focus, float band, float strength, float saturation)
    {
        // The framebuffer in pixels, which on a Retina display is twice the window's size in points
        int width = Raylib.GetRenderWidth();
        int height = Raylib.GetRenderHeight();
        if (width <= 0 || height <= 0) return;

        EnsureTargets(width, height);

        // Whatever raylib still holds in its batch belongs to this frame and has to be in the
        // framebuffer before that is copied
        Rlgl.DrawRenderBatchActive();

        // Copied out rather than drawn into a texture in the first place: the window's framebuffer
        // is multisampled, a render texture is not, and the blit resolves the samples on the way.
        // Drawing the scene straight into a texture would cost the sharp band its antialiasing.
        Rlgl.BindFramebuffer(ReadFramebuffer, 0);
        Rlgl.BindFramebuffer(DrawFramebuffer, _scene.Id);
        BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ColorBufferBit);
        Rlgl.DisableFramebuffer();

        float maxRadius = strength * RadiusPerStrength * height;
        var source = new Rectangle(0, 0, width, -height);

        SetUniforms(new Vector2(1f / width, 0f), focus, band * 0.5f, maxRadius, 1f);
        Raylib.BeginTextureMode(_horizontal);
        Raylib.BeginShaderMode(_shader);
        Raylib.DrawTextureRec(_scene.Texture, source, Vector2.Zero, Color.White);
        Raylib.EndShaderMode();
        Raylib.EndTextureMode();

        SetUniforms(new Vector2(0f, 1f / height), focus, band * 0.5f, maxRadius, saturation);
        Raylib.BeginShaderMode(_shader);
        Raylib.DrawTexturePro(_horizontal.Texture, source,
            new Rectangle(0, 0, Raylib.GetScreenWidth(), Raylib.GetScreenHeight()), Vector2.Zero, 0f, Color.White);
        Raylib.EndShaderMode();
    }

    private void SetUniforms(Vector2 blurStep, float focus, float halfBand, float maxRadius, float saturation)
    {
        Raylib.SetShaderValue(_shader, _locBlurStep, blurStep, ShaderUniformDataType.Vec2);
        Raylib.SetShaderValue(_shader, _locFocus, focus, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _locHalfBand, halfBand, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _locMaxRadius, maxRadius, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _locSaturation, saturation, ShaderUniformDataType.Float);
    }

    private void EnsureTargets(int width, int height)
    {
        if (width == _width && height == _height) return;

        UnloadTargets();
        _scene = LoadTarget(width, height);
        _horizontal = LoadTarget(width, height);
        _width = width;
        _height = height;
    }

    private static RenderTexture2D LoadTarget(int width, int height)
    {
        RenderTexture2D target = Raylib.LoadRenderTexture(width, height);

        // Bilinear, because the taps land between texels; clamped, because raylib repeats by
        // default and the blur at the top edge would pull in the bottom of the frame
        Raylib.SetTextureFilter(target.Texture, TextureFilter.Bilinear);
        Raylib.SetTextureWrap(target.Texture, TextureWrap.Clamp);
        return target;
    }

    private void UnloadTargets()
    {
        if (_width == 0) return;

        Raylib.UnloadRenderTexture(_scene);
        Raylib.UnloadRenderTexture(_horizontal);
        _width = 0;
        _height = 0;
    }

    public void Unload()
    {
        UnloadTargets();
        Raylib.UnloadShader(_shader);
    }
}
