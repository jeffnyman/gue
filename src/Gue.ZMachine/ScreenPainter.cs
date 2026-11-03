using Gue.Core.Graphics;
using Gue.ZMachine.Fonts;
using Gue.ZMachine.Graphics;
using Gue.ZMachine.Screen;

namespace Gue.ZMachine;

/// <summary>
/// Paints the screen the interpreter lays out: Rezrov's graphical program's <c>Board</c>, for a
/// Z-machine game, onto a GUE surface. The library keeps the screen as a grid of character cells,
/// the status line, the upper and lower windows and the cursor all decided; this only turns cells
/// into pixels, each character set in Liberation Mono through GUE's TrueType renderer.
/// </summary>
internal sealed class ScreenPainter
{
    /// <summary>The margin around the grid, in pixels, as <c>Board.OrdinaryPadding</c>.</summary>
    public const int Padding = 6;

    /// <summary>The cell height the font is sized for, in pixels.</summary>
    public const int DefaultCellHeight = 22;

    private readonly TrueTypeFont[] _faces = new TrueTypeFont[4];

    public ScreenPainter(int cellHeight = DefaultCellHeight)
    {
        for (int i = 0; i < 4; i++)
        {
            _faces[i] = TrueTypeFont.Load(LiberationMono.Open(bold: (i & 1) != 0, italic: (i & 2) != 0), cellHeight)
                ?? throw new InvalidOperationException("Liberation Mono did not load.");
        }

        // the cell of the fixed font, which the library divides the whole display into
        CellWidth = Math.Max(_faces[0].GetCharWidth('M'), 1);
        CellHeight = Math.Max(_faces[0].Height, 1);
    }

    public int CellWidth { get; }

    public int CellHeight { get; }

    /// <summary>The size of the picture of a grid of this many columns and rows.</summary>
    public (int Width, int Height) Size(int columns, int rows) =>
        ((columns * CellWidth) + (2 * Padding), (rows * CellHeight) + (2 * Padding));

    /// <summary>[zm 8.3.1] A Z-machine color as a pixel, after <c>Board.Brush</c>.</summary>
    public static uint Color(ScreenColor color) => color switch
    {
        ScreenColor.Black => 0x000000,
        ScreenColor.Red => 0xB22222,
        ScreenColor.Green => 0x228B22,
        ScreenColor.Yellow => 0xDAA520,
        ScreenColor.Blue => 0x4169E1,
        ScreenColor.Magenta => 0xDA70D6,
        ScreenColor.Cyan => 0x5F9EA0,
        ScreenColor.LightGray => 0xC0C0C0,
        ScreenColor.MediumGray => 0x808080,
        ScreenColor.DarkGray => 0x404040,
        _ => 0xDCDCDC,
    };

    /// <summary>
    /// Paints the whole screen, margin and all, into <paramref name="target"/>; or, while
    /// <paramref name="title"/> is given, the title picture in its place. The pictures a version 6
    /// game has drawn come from <paramref name="picture"/>, by number and the palette they were
    /// drawn with.
    /// </summary>
    public void Paint(Surface32 target, BufferedScreen screen, Pixels? title = null, Func<int, byte[]?, Pixels?>? picture = null)
    {
        if (title is not null)
        {
            PaintTitle(target, title);
            return;
        }

        lock (screen.Sync)
        {
            // the whole picture is the color the screen starts in, and only the stretches that
            // differ are painted over it
            uint plain = Paper(screen.DefaultBackground, screen);
            Array.Fill(target.Pixels, plain);

            for (int row = 0; row < screen.Height; row++)
            {
                for (int column = 0; column < screen.Width; column++)
                {
                    var cell = screen[row, column];
                    uint behind = cell.Attributes.Background == ScreenColor.Transparent ? plain : Behind(cell, screen);
                    if (behind != plain)
                    {
                        Fill(target, Padding + (column * CellWidth), Padding + (row * CellHeight), CellWidth, CellHeight, behind);
                    }
                }
            }

            // [zm 8.8.6] the pictures go over the backgrounds and under the text, the order a
            // version 6 game draws them in; [zm 8.8.1] a unit is a pixel here, so each is put at
            // the very place and size it was given
            if (picture is not null)
            {
                foreach (var placement in screen.Pictures)
                {
                    if (placement.UnitWidth > 0 && placement.UnitHeight > 0 && picture(placement.Number, placement.Palette) is { } pixels)
                    {
                        DrawScaled(target, pixels, Padding + placement.UnitLeft, Padding + placement.UnitTop, placement.UnitWidth, placement.UnitHeight);
                    }
                }
            }

            for (int row = 0; row < screen.Height; row++)
            {
                for (int column = 0; column < screen.Width; column++)
                {
                    PaintCell(target, screen, screen[row, column], row, column);
                }
            }

            // the cursor, a line under the character it is on, so that it hides nothing, in the
            // ink of that cell: Zork Zero's page is light, and the default ink would vanish on it
            if (screen.Cursor is { } cursor && cursor.Row < screen.Height && cursor.Column < screen.Width)
            {
                Fill(
                    target,
                    Padding + (cursor.Column * CellWidth),
                    Padding + ((cursor.Row + 1) * CellHeight) - 2,
                    CellWidth,
                    2,
                    Ink(screen[cursor.Row, cursor.Column].Attributes.Foreground, screen));
            }
        }
    }

    private void PaintCell(Surface32 target, BufferedScreen screen, Cell cell, int row, int column)
    {
        var attributes = cell.Attributes;
        char character = cell.Character;
        if (character is '\0' or ' ')
        {
            return;
        }

        bool reversed = attributes.Style.HasFlag(TextStyle.ReverseVideo);
        uint ink = reversed ? Paper(attributes.Background, screen) : Ink(attributes.Foreground, screen);

        // [zm 16] the character graphics font, drawn from the standard's own eight by eight
        // shapes, stretched to the cell so that the pieces of Beyond Zork's map and frames meet
        if (attributes.Font == TextAttributes.CharacterGraphicsFont)
        {
            PaintGraphic(target, CharacterGraphics.Bitmap(character), Padding + (column * CellWidth), Padding + (row * CellHeight), ink);
            return;
        }
        int face = (attributes.Style.HasFlag(TextStyle.Bold) ? 1 : 0) | (attributes.Style.HasFlag(TextStyle.Italic) ? 2 : 0);
        _faces[face].DrawChar(target, character, Padding + (column * CellWidth), Padding + (row * CellHeight), ink);
    }

    private void PaintGraphic(Surface32 target, ReadOnlySpan<byte> rows, int left, int top, uint ink)
    {
        for (int y = 0; y < CellHeight && top + y < target.Height; y++)
        {
            byte bits = rows[y * CharacterGraphics.Height / CellHeight];
            if (bits == 0)
            {
                continue;
            }

            var row = target.Row(top + y);
            for (int x = 0; x < CellWidth && left + x < target.Width; x++)
            {
                if ((bits & (0x80 >> (x * CharacterGraphics.Width / CellWidth))) != 0)
                {
                    row[left + x] = ink;
                }
            }
        }
    }

    /// <summary>
    /// The title screen, over black, as large as it will go with its own shape kept, in the middle
    /// of the window, as <c>Board.PaintTitle</c> puts it; smoothed as it is scaled.
    /// </summary>
    private static void PaintTitle(Surface32 target, Pixels picture)
    {
        Array.Fill(target.Pixels, 0u);
        if (picture.Width <= 0 || picture.Height <= 0)
        {
            return;
        }

        double scale = Math.Min((double)target.Width / picture.Width, (double)target.Height / picture.Height);
        int width = (int)(picture.Width * scale), height = (int)(picture.Height * scale);
        DrawScaled(target, picture, (target.Width - width) / 2, (target.Height - height) / 2, width, height);
    }

    /// <summary>
    /// A picture stretched to the rectangle given, smoothed as it is scaled and laid over what is
    /// there by its alpha, clipped to the surface.
    /// </summary>
    private static void DrawScaled(Surface32 target, Pixels picture, int left, int top, int width, int height)
    {
        if (picture.Width <= 0 || picture.Height <= 0)
        {
            return;
        }

        double scaleX = (double)width / picture.Width, scaleY = (double)height / picture.Height;
        Span<(int X, int Y, double Weight)> corners = stackalloc (int, int, double)[4];
        for (int y = Math.Max(0, -top); y < height && top + y < target.Height; y++)
        {
            var row = target.Row(top + y);
            double sy = Math.Clamp(((y + 0.5) / scaleY) - 0.5, 0, picture.Height - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, picture.Height - 1);
            double fy = sy - y0;
            for (int x = Math.Max(0, -left); x < width && left + x < target.Width; x++)
            {
                double sx = Math.Clamp(((x + 0.5) / scaleX) - 0.5, 0, picture.Width - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, picture.Width - 1);
                double fx = sx - x0;
                corners[0] = (x0, y0, (1 - fx) * (1 - fy));
                corners[1] = (x1, y0, fx * (1 - fy));
                corners[2] = (x0, y1, (1 - fx) * fy);
                corners[3] = (x1, y1, fx * fy);

                // each channel weighted by its alpha, then laid over what is there
                double r = 0, g = 0, b = 0, a = 0;
                foreach (var (px, py, weight) in corners)
                {
                    int at = ((py * picture.Width) + px) * 4;
                    double alpha = picture.Rgba[at + 3] / 255.0 * weight;
                    r += picture.Rgba[at] * alpha;
                    g += picture.Rgba[at + 1] * alpha;
                    b += picture.Rgba[at + 2] * alpha;
                    a += alpha;
                }

                if (a <= 0)
                {
                    continue;
                }

                uint under = row[left + x];
                row[left + x] = Surface32.Pack(
                    (byte)Math.Round(r + ((byte)(under >> 16) * (1 - a))),
                    (byte)Math.Round(g + ((byte)(under >> 8) * (1 - a))),
                    (byte)Math.Round(b + ((byte)under * (1 - a))));
            }
        }
    }

    // [zm 8.7.1] what is behind a cell: reverse video swaps the two colors
    private static uint Behind(Cell cell, BufferedScreen screen) =>
        cell.Attributes.Style.HasFlag(TextStyle.ReverseVideo)
            ? Ink(cell.Attributes.Foreground, screen)
            : Paper(cell.Attributes.Background, screen);

    // [zm 8.3] the default colors are the screen's own
    private static uint Ink(ScreenColor color, BufferedScreen screen) =>
        Color(color is ScreenColor.Default or ScreenColor.Current ? screen.DefaultForeground : color);

    private static uint Paper(ScreenColor color, BufferedScreen screen) =>
        Color(color is ScreenColor.Default or ScreenColor.Current ? screen.DefaultBackground : color);

    private static void Fill(Surface32 target, int x, int y, int width, int height, uint color)
    {
        int right = Math.Min(x + width, target.Width);
        for (int row = Math.Max(y, 0); row < Math.Min(y + height, target.Height); row++)
        {
            target.Row(row)[Math.Max(x, 0)..Math.Max(right, Math.Max(x, 0))].Fill(color);
        }
    }
}
