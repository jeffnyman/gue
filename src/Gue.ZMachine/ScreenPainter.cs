using Gue.Core.Graphics;
using Gue.ZMachine.Fonts;
using Gue.ZMachine.Screen;

namespace Gue.ZMachine;

/// <summary>
/// Paints the screen the interpreter lays out: Rezrov's graphical program's <c>Board</c>, for a
/// Z-machine game, onto a GUE surface. The library keeps the screen as a grid of character cells,
/// the status line, the upper and lower windows and the cursor all decided; this only turns cells
/// into pixels, each character set in Liberation Mono through GUE's TrueType renderer.
/// </summary>
public sealed class ScreenPainter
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

    /// <summary>Paints the whole screen, margin and all, into <paramref name="target"/>.</summary>
    public void Paint(Surface32 target, BufferedScreen screen)
    {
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
                    uint behind = Behind(cell, screen);
                    if (behind != plain)
                    {
                        Fill(target, Padding + (column * CellWidth), Padding + (row * CellHeight), CellWidth, CellHeight, behind);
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

            // the cursor, a line under the character it is on, so that it hides nothing
            if (screen.Cursor is { } cursor)
            {
                Fill(
                    target,
                    Padding + (cursor.Column * CellWidth),
                    Padding + ((cursor.Row + 1) * CellHeight) - 2,
                    CellWidth,
                    2,
                    Ink(screen.DefaultForeground, screen));
            }
        }
    }

    private void PaintCell(Surface32 target, BufferedScreen screen, Cell cell, int row, int column)
    {
        var attributes = cell.Attributes;

        // [zm 16] the character graphics font as the nearest Unicode characters, as far as the
        // font has them
        char character = attributes.Font == TextAttributes.CharacterGraphicsFont
            ? CharacterGraphics.ToUnicode(cell.Character)
            : cell.Character;
        if (character is '\0' or ' ')
        {
            return;
        }

        bool reversed = attributes.Style.HasFlag(TextStyle.ReverseVideo);
        uint ink = reversed ? Paper(attributes.Background, screen) : Ink(attributes.Foreground, screen);
        int face = (attributes.Style.HasFlag(TextStyle.Bold) ? 1 : 0) | (attributes.Style.HasFlag(TextStyle.Italic) ? 2 : 0);
        _faces[face].DrawChar(target, character, Padding + (column * CellWidth), Padding + (row * CellHeight), ink);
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
