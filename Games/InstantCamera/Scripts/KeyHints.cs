using Raylib_cs;
using VoxelEngine.UI;

namespace Games.InstantCamera;

/// <summary>
/// Draws what <see cref="Controls"/> says about the keys: the line of the moment, the camera's
/// settings beside the pocket, and the list of all keys. A key is in the accent colour and what
/// it does in ink, on a dark plate, so that it reads the same over a bright sky, at night, on
/// the black the viewfinder leaves around its frame and on the paper of a raised print.
/// </summary>
internal static class KeyHints
{
    private static readonly Color Plate = new(10, 14, 22, 170);
    private static readonly Color Between = new(150, 160, 175, 255);

    /// <summary>What a key that does nothing at the moment is drawn with, in the list of all keys</summary>
    private const byte NotNow = 110;

    /// <summary>Parts of hints in a row from a left edge, on a plate that fits them</summary>
    public static void Draw(IReadOnlyList<LinePart> parts, int x, int y, int size)
    {
        if (parts.Count == 0) return;

        Raylib.DrawRectangle(x - 8, y - 6, Width(parts, size) + 16, size + 12, Plate);
        DrawParts(parts, x, y, size);
    }

    /// <summary>The same around a middle, for what belongs to the middle of the view</summary>
    public static void DrawCentred(IReadOnlyList<LinePart> parts, int centreX, int y, int size)
        => Draw(parts, centreX - Width(parts, size) / 2, y, size);

    /// <summary>A word on what is in the middle of the view, under it</summary>
    public static void DrawNote(string text, int centreX, int y, int size)
    {
        int width = Raylib.MeasureText(text, size);

        Raylib.DrawRectangle(centreX - width / 2 - 8, y - 5, width + 16, size + 10, Plate);
        Hud.Text(text, centreX - width / 2, y, size);
    }

    /// <summary>
    /// Every key of the game in two columns, over the middle of the view while the game goes
    /// on under it. Those that would do nothing in the situation of the moment are dim: the
    /// list says what works when by showing it.
    /// </summary>
    public static void DrawAll(Situation now, int screenWidth, int screenHeight)
    {
        const int size = 16;
        const int row = 20;
        const int keysWide = 124;
        const int columnWide = 480;
        const int pad = 20;
        const int top = 44;

        ControlGroup[][] columns =
        {
            new[] { ControlGroup.Camera, ControlGroup.Prints, ControlGroup.Game },
            new[] { ControlGroup.OnFoot, ControlGroup.AtTheWheel, ControlGroup.Flying, ControlGroup.World },
        };

        int tallest = columns.Max(Rows);
        int width = pad + columns.Length * columnWide;
        int height = top + tallest * row + pad;
        int left = (screenWidth - width) / 2;
        int above = Math.Max(8, (screenHeight - height) / 2);

        // Twice the plate: a list is read line by line, also over the white of a raised print
        Raylib.DrawRectangle(left, above, width, height, Plate);
        Hud.Panel(left, above, width, height);
        Hud.Text("ALL KEYS", left + pad, above + 14, 20);

        LinePart[] legend = { new(Controls.AllKeys, Controls.AllKeys.Keys, "closes this list | dim: not at the moment") };
        DrawParts(legend, left + width - pad - Width(legend, size), above + 16, size);

        for (int column = 0; column < columns.Length; column++)
        {
            int x = left + pad + column * columnWide;
            int y = above + top;

            foreach (ControlGroup group in columns[column])
            {
                Hud.Text(Controls.Heading(group), x, y + 6, 14, Between);
                y += row + 6;

                foreach (Control control in Controls.All)
                {
                    if (control.Group != group) continue;

                    byte alpha = control.Works(now) ? (byte)255 : NotNow;
                    Hud.Text(control.Keys, x, y, size, Hud.Accent with { A = alpha });
                    Hud.Text(control.Does, x + keysWide, y, size, Hud.Ink with { A = alpha });
                    y += row;
                }
            }
        }

        // A heading and the gap over it take a row and a little more
        static int Rows(ControlGroup[] groups)
            => groups.Sum(group => 2 + Controls.All.Count(control => control.Group == group));
    }

    private static void DrawParts(IReadOnlyList<LinePart> parts, int x, int y, int size)
    {
        int gap = Gap(size);

        for (int i = 0; i < parts.Count; i++)
        {
            LinePart part = parts[i];

            if (i > 0)
            {
                Hud.Text("|", x + gap, y, size, Between);
                x += gap + Raylib.MeasureText("|", size) + gap;
            }

            if (!part.IsNote)
            {
                Hud.Text(part.Keys, x, y, size, Hud.Accent);
                x += Raylib.MeasureText(part.Keys, size) + gap;
            }

            Hud.Text(part.Words, x, y, size, part.IsNote || part.Stressed ? Hud.Warning : Hud.Ink);
            x += Raylib.MeasureText(part.Words, size);
        }
    }

    private static int Width(IReadOnlyList<LinePart> parts, int size)
    {
        int gap = Gap(size);
        int width = 0;

        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) width += gap + Raylib.MeasureText("|", size) + gap;
            if (!parts[i].IsNote) width += Raylib.MeasureText(parts[i].Keys, size) + gap;

            width += Raylib.MeasureText(parts[i].Words, size);
        }

        return width;
    }

    /// <summary>The room between a key and what it does, and on either side of the stroke between two parts</summary>
    private static int Gap(int size) => size * 2 / 5;
}
