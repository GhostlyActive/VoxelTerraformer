using Raylib_cs;

namespace Games.InstantCamera;

/// <summary>The instant camera, built from boxes like the world around it</summary>
internal static class CameraModel
{
    private static readonly Color Body = new(232, 228, 216, 255);
    private static readonly Color Housing = new(46, 46, 50, 255);
    private static readonly Color Black = new(22, 22, 24, 255);
    private static readonly Color Glass = new(44, 62, 84, 255);
    private static readonly Color Shutter = new(206, 46, 40, 255);

    private static readonly Color[] Rainbow =
    {
        new(214, 62, 52, 255), new(236, 140, 44, 255), new(240, 204, 60, 255), new(92, 170, 82, 255), new(58, 118, 196, 255),
    };

    /// <summary>The camera centred on its frame's origin, lens towards -z, the back with the eyepiece towards the player</summary>
    public static void Draw(ViewModelPainter painter, in Placement camera)
    {
        painter.Box(camera, new(-0.08f, -0.055f, -0.06f), new(0.08f, 0.045f, 0.06f), Body);
        painter.Box(camera, new(-0.08f, 0.045f, -0.06f), new(0.08f, 0.08f, 0.06f), Housing);
        painter.Box(camera, new(-0.058f, 0.052f, 0.06f), new(-0.022f, 0.074f, 0.07f), Black);  // eyepiece
        painter.Box(camera, new(0.034f, 0.08f, -0.048f), new(0.062f, 0.09f, -0.02f), Shutter);
        painter.Box(camera, new(-0.036f, -0.036f, -0.085f), new(0.036f, 0.036f, -0.06f), Black); // lens barrel
        painter.Box(camera, new(-0.024f, -0.024f, -0.088f), new(0.024f, 0.024f, -0.085f), Glass);

        // The rainbow stripe, the mark of an instant camera, down the back where the player sees it
        for (int i = 0; i < Rainbow.Length; i++)
        {
            float x = -0.07f + i * 0.006f;
            painter.Box(camera, new(x, -0.045f, 0.06f), new(x + 0.006f, 0.035f, 0.063f), Rainbow[i]);
        }
    }
}

/// <summary>A print: the picture in a paper rim, with the wide strip at the bottom that it is held by</summary>
internal static class PrintModel
{
    /// <summary>Width of the rim as a share of half the picture's side</summary>
    public const float RimShare = 0.06f;

    /// <summary>The bottom strip is this many rims tall</summary>
    public const float StripRims = 3.5f;

    private static readonly Color Paper = new(246, 244, 236, 255);

    /// <summary>The grey-brown of instant film before the picture comes through</summary>
    private static readonly Color Unexposed = new(96, 90, 80, 255);

    /// <summary>The print facing +z in its frame, the picture <paramref name="half"/> metres from centre to edge</summary>
    public static void Draw(ViewModelPainter painter, in Placement print, Photograph photograph, float half, float alpha)
    {
        float rim = half * RimShare;
        float strip = rim * StripRims;
        Color paper = Fade(Paper, alpha);

        // The rim in four strips around the picture rather than one sheet behind it, so a print
        // fading out does not show paper through the picture
        painter.Quad(print, -half - rim, half + rim, half, half + rim, 0f, paper);
        painter.Quad(print, -half - rim, half + rim, -half - strip, -half, 0f, paper);
        painter.Quad(print, -half - rim, -half, -half, half, 0f, paper);
        painter.Quad(print, half, half + rim, -half, half, 0f, paper);

        painter.Quad(print, -half, half, -half, half, 0f, Fade(Color.White, alpha), photograph.Picture.Id);
        painter.Quad(print, -half, half, -half, half, 0.001f, Fade(Unexposed, photograph.Cover * alpha));
    }

    private static Color Fade(Color color, float alpha) => new(color.R, color.G, color.B, (byte)(Math.Clamp(alpha, 0f, 1f) * color.A));
}
