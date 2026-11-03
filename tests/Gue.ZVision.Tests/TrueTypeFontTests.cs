using Gue.ZVision.Graphics;
using Gue.ZVision.Text;

namespace Gue.ZVision.Tests;

/// <summary>
/// The managed TrueType font on the built-in Liberation fonts: the size metrics, advances and
/// kerning FreeType 2 gives ScummVM's TTFFont (worked out from the font tables below, and checked
/// against FreeType 2.13), the character map, the rendered glyphs, and the Graphics::Font string
/// width, alignment and clipping.
/// </summary>
/// <remarks>
/// LiberationSans-Regular's tables: unitsPerEm 2048; OS/2 usWinAscent 1854, usWinDescent 434;
/// hhea ascender 1854, descender -434, lineGap 67 (so FreeType's face height is 2355),
/// advanceWidthMax 2740; head.flags bit 3 set (integer ppem); no VDMX or hdmx; a format 0 kern
/// table of 908 pairs; cmap 3/1 format 4.
/// </remarks>
public class TrueTypeFontTests
{
    private const string Sans = "LiberationSans-Regular.ttf";

    private static TrueTypeFont Font(string name, int size, TtfSizeMode mode = TtfSizeMode.Cell, bool monochrome = false)
        => TrueTypeFont.Load(LiberationFonts.Open(name)!, size, mode, monochrome) ?? throw new InvalidOperationException(name);

    [Fact]
    public void AllTwelveLiberationFontsAreBuiltIn()
    {
        Assert.Equal(12, LiberationFonts.FileNames.Count);
        foreach (string name in LiberationFonts.FileNames)
        {
            var data = LiberationFonts.Open(name);
            Assert.NotNull(data);
            Assert.NotNull(TrueTypeFont.Load(data, 14));
        }

        Assert.Equal(LiberationFonts.Open("LiberationSerif-BoldItalic.ttf"), LiberationFonts.Open("liberationserif-bolditalic.TTF"));
        Assert.Null(LiberationFonts.Open("arial.ttf"));
        Assert.Equal("Liberation Mono", Font("LiberationMono-Bold.ttf", 12).FamilyName);
    }

    [Fact]
    public void WhatIsNotATrueTypeFontDoesNotLoad()
    {
        Assert.Null(TrueTypeFont.Load(new byte[100], 12));
        Assert.Null(TrueTypeFont.Load("not a font at all"u8.ToArray(), 12));
    }

    // Cell sizes become point sizes from the Windows ascent and descent (no VDMX table):
    // round(2048 * cell / 2288). At 72 dpi the ppem is the point size and the scale is
    // ppem * 64 / 2048 in 16.16 (ppem * 2048). FreeType rounds the scaled ascender up, the
    // descender down, the height and max advance to nearest (26.6), and ScummVM then takes
    // (x + 63) / 64, or x / 64 for the descender. For cell 14: 13 pt, scale 26624;
    // ascender 1854 * 26624 / 65536 = 753.2 -> 768 -> 12; descender -176.3 -> -192 -> -3;
    // height 2355 -> 956.7 -> 960 -> 15; max advance 2740 -> 1113.1 -> 1088 -> 17.
    [Theory]
    [InlineData(12, 10, -3, 13, 15)] // 11 pt: 637.3 / -149.2 / 809.5 / 941.9 in 26.6
    [InlineData(14, 12, -3, 15, 17)] // 13 pt
    [InlineData(16, 13, -3, 16, 19)] // 14 pt: 811.1 / -189.9 / 1030.3 / 1198.8
    [InlineData(20, 17, -4, 21, 24)] // 18 pt: 1042.9 / -244.1 / 1324.7 / 1541.3
    public void CellSizeMetricsAreFreeTypes(int cell, int ascent, int descent, int height, int maxWidth)
    {
        var font = Font(Sans, cell);
        Assert.Equal(ascent, font.Ascent);
        Assert.Equal(descent, font.Descent);
        Assert.Equal(height, font.Height);
        Assert.Equal(maxWidth, font.MaxCharWidth);
        Assert.Equal("Liberation Sans", font.FamilyName);
    }

    [Fact]
    public void CharacterSizeIsThePointSize()
    {
        // cell 14 is 13 pt, so asking for 13 pt directly gives the same font
        var cell = Font(Sans, 14);
        var points = Font(Sans, 13, TtfSizeMode.Character);
        Assert.Equal((cell.Ascent, cell.Height, cell.MaxCharWidth), (points.Ascent, points.Height, points.MaxCharWidth));
        Assert.Equal(cell.GetStringWidth("Zork Nemesis"), points.GetStringWidth("Zork Nemesis"));
    }

    [Fact]
    public void TheCharacterMapIsTheWindowsUnicodeOne()
    {
        var file = TrueTypeFontFile.Parse(LiberationFonts.Open(Sans)!);
        Assert.Equal(36, file.GlyphIndex('A'));
        Assert.Equal(57, file.GlyphIndex('V'));
        Assert.Equal(3, file.GlyphIndex(' '));
        Assert.NotEqual(0, file.GlyphIndex('é'));
        Assert.NotEqual(0, file.GlyphIndex(0x20AC)); // the euro sign, past Latin-1
        Assert.Equal(0, file.GlyphIndex(0x10FFFF));

        var font = Font(Sans, 14);
        Assert.Equal(0, font.GetCharWidth(0x10FFFF));
        Assert.Equal(ZRect.Empty, font.GetBoundingBox(0x10FFFF));
        Assert.True(font.GetCharWidth(0x20AC) > 0);
    }

    [Fact]
    public void AdvancesAreTheHintedRoundedWidths()
    {
        // hinting puts the phantom points on whole pixels: round(round(advanceWidth * scale) / 64)
        var file = TrueTypeFontFile.Parse(LiberationFonts.Open(Sans)!);
        foreach (int points in new[] { 9, 13, 20 })
        {
            var font = Font(Sans, points, TtfSizeMode.Character);
            long scale = points * 2048L; // points * 64 * 65536 / 2048
            for (int chr = 32; chr < 256; chr++)
            {
                int glyph = file.GlyphIndex(chr);
                if (glyph == 0)
                {
                    continue;
                }

                long scaled = (file.HorizontalMetrics(glyph).Advance * scale + 0x8000) >> 16;
                Assert.Equal((int)((scaled + 32) / 64), font.GetCharWidth(chr));
            }
        }

        // a few as FreeType 2.13 gives them at 12 pt: 'A' 1366 units -> 8, 'W' 1933 -> 11
        var twelve = Font(Sans, 12, TtfSizeMode.Character);
        Assert.Equal([8, 7, 3, 11, 3], "AgjW ".Select(c => twelve.GetCharWidth(c)));
    }

    [Theory]
    [InlineData(13, "AV", 0)] // -152 units: -61.75 (26.6), * 13 / 25 below 25 ppem = -32.1, rounds to 0
    [InlineData(13, "To", -1)] // -227: -92.2 -> -48 -> -64
    [InlineData(20, "AV", -1)] // -95 -> -76 -> -64
    [InlineData(20, "P.", -2)]
    [InlineData(27, "AV", -2)] // -128.25 at 27 ppem, not scaled down: -128
    [InlineData(27, "To", -3)]
    [InlineData(27, "oo", 0)] // not in the table
    public void KerningIsTheKernTablesScaledAndRounded(int points, string pair, int expected)
    {
        Assert.Equal(expected, Font(Sans, points, TtfSizeMode.Character).GetKerningOffset(pair[0], pair[1]));
    }

    [Fact]
    public void LiberationMonoHasNoKerning()
    {
        var mono = Font("LiberationMono-Regular.ttf", 30);
        Assert.Equal(0, mono.GetKerningOffset('A', 'V'));
        Assert.Equal(mono.GetCharWidth('A') * 6, mono.GetStringWidth("AVATAR"));
    }

    [Fact]
    public void LettersRenderInsideTheirBoundingBoxes()
    {
        foreach (bool monochrome in new[] { false, true })
        {
            var font = Font(Sans, 16, monochrome: monochrome);
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz")
            {
                var box = font.GetBoundingBox(c);
                var image = font.GetGlyphImage(c)!;
                Assert.False(box.IsEmpty, $"{c}");
                Assert.Equal(box.Width * box.Height, image.Length);
                Assert.Contains(image, value => value != 0);
                Assert.InRange(box.Top, 0, font.Ascent);
                Assert.InRange(box.Bottom, box.Top + 1, font.Ascent - font.Descent + 1);
                Assert.InRange(box.Left, -2, font.GetCharWidth(c));
                if (monochrome)
                {
                    Assert.All(image, value => Assert.True(value is 0 or 255));
                }
            }

            // the space has no outline: an empty box (monochrome rounding makes it one pixel)
            var space = font.GetBoundingBox(' ');
            Assert.Equal(monochrome ? 1 : 0, space.Width * space.Height);
        }
    }

    [Fact]
    public void TheSmoothRasterizerMatchesFreeType()
    {
        // FreeType 2.13's unhinted (FT_LOAD_NO_HINTING) 'o' of Liberation Sans at 12 pt:
        // bitmap_left 0, bitmap_top 7, 7 x 8
        string[] expected =
        [
            "00054f683a0000",
            "03c89861c28100",
            "4ece00001ff706",
            "75a4000000f721",
            "6bac000002fc15",
            "2fe80c0047d900",
            "0078d6b5d43a00",
            "00000314000000",
        ];
        var font = TrueTypeFont.Load(LiberationFonts.Open(Sans)!, 12, TtfSizeMode.Character, monochrome: false, hinted: false)!;
        var box = font.GetBoundingBox('o');
        Assert.Equal(new ZRect(0, font.Ascent - 7, 7, font.Ascent - 7 + 8), box);
        Assert.Equal(Convert.FromHexString(string.Concat(expected)), font.GetGlyphImage('o'));
    }

    [Fact]
    public void HorizontalPlacementMatchesHintedFreeType()
    {
        // bitmap_left and width with FT_LOAD_TARGET_NORMAL at 12 pt (the v40 interpreter leaves x alone)
        var font = Font(Sans, 12, TtfSizeMode.Character);
        foreach (var (c, left, width) in new[] { ('A', 0, 8), ('g', 0, 6), ('j', -1, 3), ('W', 0, 12) })
        {
            var box = font.GetBoundingBox(c);
            Assert.Equal((left, width), (box.Left, box.Width));
        }
    }

    [Fact]
    public void StringWidthIsTheAdvancesPlusTheKerning()
    {
        var font = Font(Sans, 30);
        const string text = "AVATAR To Yo, P.";
        int expected = 0;
        for (int i = 0; i < text.Length; i++)
        {
            expected += font.GetCharWidth(text[i]) + (i > 0 ? font.GetKerningOffset(text[i - 1], text[i]) : 0);
        }

        Assert.Equal(expected, font.GetStringWidth(text));
        Assert.True(font.GetStringWidth("AV") < font.GetCharWidth('A') + font.GetCharWidth('V'));
        Assert.Equal(0, font.GetStringWidth(string.Empty));
    }

    [Fact]
    public void DrawingTouchesOnlyTheGlyphBoxes()
    {
        var font = Font(Sans, 18);
        const string text = "Quick fox";
        const ushort background = 0x1234, white = 0x7FFF;
        var surface = new Surface555(200, 40);
        surface.Fill(background);
        font.DrawString(surface, text, 10, 5, 180, white);

        // the union of each character's box at its pen position
        ZRect? expected = null;
        int x = 10;
        char last = '\0';
        foreach (char c in text)
        {
            x += font.GetKerningOffset(last, c);
            last = c;
            var box = font.GetBoundingBox(c);
            if (!box.IsEmpty)
            {
                box = box.Translate(x, 5);
                expected = expected is { } e ? e.Extend(box) : box;
            }

            x += font.GetCharWidth(c);
        }

        ZRect? changed = null;
        for (int py = 0; py < surface.Height; py++)
        {
            for (int px = 0; px < surface.Width; px++)
            {
                if (surface[px, py] != background)
                {
                    var pixel = ZRect.At(px, py, 1, 1);
                    changed = changed is { } u ? u.Extend(pixel) : pixel;
                }
            }
        }

        Assert.NotNull(changed);
        Assert.Equal(expected, expected!.Value.Extend(changed!.Value));

        // a fully covered pixel takes the colour itself
        Assert.Contains(surface.Data, value => value == white);
    }

    [Fact]
    public void BlendingMixesWithTheBackground()
    {
        // the edges of an 'o' are partly covered: those pixels get a colour between the
        // background and the text's
        var font = Font(Sans, 12, TtfSizeMode.Character);
        var surface = new Surface555(20, 20);
        font.DrawChar(surface, 'o', 2, 2, 0x7FFF);
        var values = surface.Data.Distinct().ToArray();
        Assert.Contains((ushort)0, values);
        Assert.Contains((ushort)0x7FFF, values);
        Assert.Contains(values, v => v != 0 && v != 0x7FFF);
    }

    [Theory]
    [InlineData(nameof(TextAlign.Center))]
    [InlineData(nameof(TextAlign.Right))]
    public void AlignmentShiftsTheStartWithinTheWidth(string alignName)
    {
        var align = Enum.Parse<TextAlign>(alignName);
        var font = Font("LiberationSerif-Regular.ttf", 22);
        const string text = "Grand Inquisitor";
        const int x = 20, w = 250;
        int width = font.GetStringWidth(text);
        int start = align == TextAlign.Center ? x + (w - width) / 2 : x + w - width;

        var aligned = new Surface555(300, 30);
        font.DrawString(aligned, text, x, 3, w, 0x03E0, align);

        // left-aligned at the shifted start, with the right edge where the aligned one had it
        var left = new Surface555(300, 30);
        font.DrawString(left, text, start, 3, x + w - start, 0x03E0);
        Assert.Equal(left.Data, aligned.Data);
    }

    [Fact]
    public void DrawingStopsAtTheFirstCharacterPastTheWidth()
    {
        var font = Font(Sans, 20);
        const string text = "iiiiiiiiiiiiiiiiiiii";
        int advance = font.GetCharWidth('i');
        var box = font.GetBoundingBox('i');

        // room for three: the fourth 'i' ends at 3 * advance + box.Right, past x + w + 1
        int w = 3 * advance + box.Right - 1 - 1;
        var clipped = new Surface555(400, 40);
        font.DrawString(clipped, text, 0, 0, w, 0x7FFF);
        var three = new Surface555(400, 40);
        font.DrawString(three, "iii", 0, 0, 400, 0x7FFF);
        Assert.Equal(three.Data, clipped.Data);

        // one more pixel lets the fourth in
        var four = new Surface555(400, 40);
        font.DrawString(four, text, 0, 0, w + 1, 0x7FFF);
        Assert.NotEqual(three.Data, four.Data);
    }

    [Fact]
    public void GlyphsAreClippedToTheSurface()
    {
        var font = Font(Sans, 30);
        var surface = new Surface555(12, 12);
        font.DrawString(surface, "WWW", -7, -9, 100, 0x7FFF);
        font.DrawChar(surface, 'M', 8, 8, 0x7FFF);
        font.DrawChar(surface, 'M', 100, 100, 0x7FFF);
        Assert.Contains(surface.Data, value => value != 0);
    }

    /// <summary>A monochrome glyph as rows of '#' and '.'.</summary>
    private static string[] MonoRows(TrueTypeFont font, char c)
    {
        var box = font.GetBoundingBox(c);
        var image = font.GetGlyphImage(c)!;
        return [.. Enumerable.Range(0, box.Height).Select(y => string.Concat(Enumerable.Range(0, box.Width).Select(x => image[y * box.Width + x] != 0 ? '#' : '.')))];
    }

    [Fact]
    public void TheHelpScreensTKeepsItsTopAndCrossbar()
    {
        // Grand Inquisitor's help1.str asks for "Courier New" POINT 14 (bold on and off), drawn
        // sharp: Liberation Mono at cell 14, which is round(2048 * 14 / 2320) = 12 pt. The stem
        // above the crossbar and the crossbar are both thinner than a pixel between pixel
        // centres; drop-out control keeps them, as FreeType's does
        foreach (string name in new[] { "LiberationMono-Regular.ttf", "LiberationMono-Bold.ttf" })
        {
            var rows = MonoRows(Font(name, 14, monochrome: true), 't');
            int crossbar = Array.FindIndex(rows, row => row.Count(c => c == '#') >= 3);
            Assert.True(crossbar > 0, name);
            Assert.Contains('#', rows[0]);
            Assert.True(rows[crossbar].Count(c => c == '#') > rows[crossbar + 1].Count(c => c == '#'), name);
        }
    }

    [Fact]
    public void MonochromeGlyphsMatchFreeType()
    {
        // FreeType 2.13's FT_RENDER_MODE_MONO bitmaps of the unhinted outlines: the 't' of
        // Liberation Mono at 12 pt with smart drop-outs excluding stubs (what the Liberation
        // fonts' instructions select), and the 'e' of Liberation Sans at 9 pt both that way and
        // with the simple drop-outs FreeType uses for an unhinted glyph
        var mono = Font("LiberationMono-Regular.ttf", 12, TtfSizeMode.Character, monochrome: true);
        Assert.Equal([".#...", ".#...", ".###.", ".#...", ".#...", ".#...", ".#...", ".####"], MonoRows(mono, 't'));
        Assert.Equal(new ZRect(1, mono.Ascent - 8, 6, mono.Ascent), mono.GetBoundingBox('t'));

        var smart = Font(Sans, 9, TtfSizeMode.Character, monochrome: true);
        Assert.Equal([".###.", "#...#", "#####", "#....", ".###."], MonoRows(smart, 'e'));
        Assert.Equal(["#..#", ".#.#", "..#.", ".##.", "#..#"], MonoRows(smart, 'x'));

        var simple = TrueTypeFont.Load(LiberationFonts.Open(Sans)!, 9, TtfSizeMode.Character, monochrome: true, hinted: false)!;
        Assert.Equal([".###.", "#..#.", "#####", "#....", ".###."], MonoRows(simple, 'e'));
        Assert.Equal(["#..#", ".##.", "..#.", ".##.", "#..#"], MonoRows(simple, 'x'));
    }

    [Theory]
    [InlineData("LiberationSans-Regular.ttf")]
    [InlineData("LiberationSans-Bold.ttf")]
    [InlineData("LiberationMono-Regular.ttf")]
    [InlineData("LiberationMono-Bold.ttf")]
    public void MonochromeLettersStayInOnePiece(string name)
    {
        // no stroke breaks: each letter is one 8-connected shape (i and j may have their dot
        // apart; at 9 pt Sans the dot, smaller than a pixel and all stub, is not drawn at all).
        // Serif's hairlines can still break at some sizes (its 'c' at 11 pt), as they do in
        // FreeType without hinting
        for (int points = 9; points <= 14; points++)
        {
            var font = Font(name, points, TtfSizeMode.Character, monochrome: true);
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz")
            {
                var rows = MonoRows(font, c);
                Assert.True(Pieces(rows) is >= 1 and <= 2 && (Pieces(rows) == 1 || c is 'i' or 'j'), $"{name} {points} pt '{c}': {string.Join(" / ", rows)}");
            }
        }
    }

    private static int Pieces(string[] rows)
    {
        int height = rows.Length, width = height > 0 ? rows[0].Length : 0, pieces = 0;
        var seen = new bool[height, width];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (rows[y][x] != '#' || seen[y, x])
                {
                    continue;
                }

                pieces++;
                var stack = new Stack<(int X, int Y)>([(x, y)]);
                seen[y, x] = true;
                while (stack.TryPop(out var p))
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = p.X + dx, ny = p.Y + dy;
                            if (nx >= 0 && ny >= 0 && nx < width && ny < height && rows[ny][nx] == '#' && !seen[ny, nx])
                            {
                                seen[ny, nx] = true;
                                stack.Push((nx, ny));
                            }
                        }
                    }
                }
            }
        }

        return pieces;
    }
}
