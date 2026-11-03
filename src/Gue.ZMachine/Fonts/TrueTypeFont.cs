using Gue.Core.Graphics;
using static Gue.ZMachine.Fonts.TrueTypeFontMath;

namespace Gue.ZMachine.Fonts;

/// <summary>
/// Graphics::TTFSizeMode: whether the size is the cell height in pixels (the point size then
/// comes from the VDMX table or the font's ascent and descent) or the point size itself.
/// </summary>
internal enum TtfSizeMode
{
    Cell,
    Character,
}

/// <summary>
/// GUE's TrueType renderer, copied from the Z-Vision engine, where it is a port of ScummVM's
/// <c>Graphics::TTFFont</c> (<c>graphics/fonts/ttf.cpp</c>) together with the
/// <c>Graphics::Font</c> string functions (<c>graphics/font.cpp</c>), without FreeType: the
/// TrueType tables are read directly, the size metrics, advances and kerning are computed with
/// FreeType's fixed-point formulas for a hinted (FT_LOAD_TARGET_NORMAL or _MONO) load at 72 dpi,
/// and the glyphs are rendered by a port of FreeType's smooth rasterizer (or a pixel-centre
/// monochrome one).
/// </summary>
/// <remarks>
/// The TrueType bytecode is not interpreted, so a glyph's shape (and so its bitmap box) is that
/// of the unhinted outline: FreeType's v40 interpreter mostly moves points vertically, snapping
/// stems and heights to the pixel grid, which this leaves as anti-aliased edges. The size
/// metrics, advances and kerning do not depend on the bytecode and match FreeType exactly (except
/// monochrome advances, which full hinting may widen or narrow by a pixel).
/// </remarks>
internal sealed class TrueTypeFont
{
    private readonly TrueTypeFontFile _file;
    private readonly bool _monochrome;
    private readonly bool _hinted;
    private readonly int _xScale;
    private readonly int _yScale;
    private readonly int _ppem;
    private readonly Dictionary<int, Glyph?> _glyphs = [];

    private TrueTypeFont(TrueTypeFontFile file, int pointSize, bool monochrome, bool hinted)
    {
        _file = file;
        _monochrome = monochrome;
        _hinted = hinted;

        // FT_Set_Char_Size(face, 0, pointSize * 64, 0, 0): 72 dpi, so the ppem is the point size;
        // with head.flags bit 3 tt_size_reset recomputes the scale from the integer ppem
        int scaled = Math.Max(pointSize, 1) * 64;
        _ppem = (scaled + 32) >> 6;
        int unitsPerEm = file.UnitsPerEm;
        if ((file.HeadFlags & 8) != 0)
        {
            scaled = _ppem << 6;
        }

        _xScale = DivFix(scaled, unitsPerEm);
        _yScale = _xScale;

        // ft_recompute_scaled_metrics, then ScummVM's ftCeil26_6 and ftFloor26_6
        var (ascender, descender, height) = file.FaceVerticalMetrics();
        Ascent = Ceil26Dot6(PixCeil(MulFix(ascender, _yScale)));
        Descent = Floor26Dot6(PixFloor(MulFix(descender, _yScale)));
        Height = Ceil26Dot6(PixRound(MulFix(height, _yScale)));
        MaxCharWidth = Ceil26Dot6(PixRound(MulFix(file.AdvanceWidthMax, _xScale)));
        FamilyName = file.FamilyName;
    }

    /// <summary>getFontHeight: the size metrics' height (ascent - descent + line gap), rounded.</summary>
    public int Height { get; }

    /// <summary>getFontAscent: the ascender, rounded up.</summary>
    public int Ascent { get; }

    /// <summary>The descender, rounded down (so negative): TTFFont's _descent.</summary>
    public int Descent { get; }

    /// <summary>getMaxCharWidth: hhea's advanceWidthMax at this size.</summary>
    public int MaxCharWidth { get; }

    /// <summary>getFontName: the face's family name.</summary>
    public string FamilyName { get; }

    /// <summary>
    /// loadTTFFont: the font at <paramref name="size"/>, with the ISO-8859-1 characters rendered
    /// up front and the rest as they are asked for; null if the data is not a usable TrueType font
    /// or has none of those characters.
    /// </summary>
    public static TrueTypeFont? Load(byte[] data, int size, TtfSizeMode sizeMode = TtfSizeMode.Cell, bool monochrome = false)
        => Load(data, size, sizeMode, monochrome, hinted: true);

    /// <summary>Load, or with <paramref name="hinted"/> false FT_LOAD_NO_HINTING's metrics (for testing the rasterizer).</summary>
    internal static TrueTypeFont? Load(byte[] data, int size, TtfSizeMode sizeMode, bool monochrome, bool hinted)
    {
        TrueTypeFontFile file;
        try
        {
            file = TrueTypeFontFile.Parse(data);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }

        var font = new TrueTypeFont(file, ComputePointSize(file, size, sizeMode), monochrome, hinted);
        for (int chr = 0; chr < 256; chr++)
        {
            font._glyphs[chr] = font.CacheGlyph(chr);
        }

        return font._glyphs.Values.Any(glyph => glyph is not null) ? font : null;
    }

    /// <summary>getCharWidth: the advance in whole pixels, 0 for a character without a glyph.</summary>
    public int GetCharWidth(int chr) => Find(chr)?.Advance ?? 0;

    /// <summary>
    /// getKerningOffset: FT_Get_Kerning's FT_KERNING_DEFAULT value from the 'kern' table (scaled,
    /// reduced below 25 ppem, rounded to pixels), divided down to pixels.
    /// </summary>
    public int GetKerningOffset(int left, int right)
    {
        if (!_file.HasKerning)
        {
            return 0;
        }

        var leftGlyph = Find(left);
        var rightGlyph = Find(right);
        if (leftGlyph is null || rightGlyph is null)
        {
            return 0;
        }

        int kerning = MulFix(_file.Kerning(leftGlyph.Slot, rightGlyph.Slot), _xScale);

        // "we scale down kerning values for small ppem values to avoid that rounding makes them too big"
        if (_ppem < 25)
        {
            kerning = MulDiv(kerning, _ppem, 25);
        }

        return PixRound(kerning) / 64;
    }

    /// <summary>The glyph's coverage bitmap, top row first, as wide as its bounding box; null without a glyph.</summary>
    internal byte[]? GetGlyphImage(int chr) => Find(chr)?.Image;

    /// <summary>
    /// drawChar: the glyph blended into the surface with the cell's top-left at (x, y), clipped to
    /// the surface. Fully covered pixels take the colour; partly covered ones are mixed with what
    /// is there in proportion to the coverage.
    /// </summary>
    public void DrawChar(Surface32 dst, int chr, int x, int y, uint color)
    {
        var glyph = Find(chr);
        if (glyph is null)
        {
            return;
        }

        x += glyph.XOffset;
        y += glyph.YOffset;
        int sR = (byte)(color >> 16), sG = (byte)(color >> 8), sB = (byte)color;
        for (int row = Math.Max(0, -y); row < glyph.Height && y + row < dst.Height; row++)
        {
            var dstRow = dst.Row(y + row);
            int src = row * glyph.Width;
            for (int col = Math.Max(0, -x); col < glyph.Width && x + col < dst.Width; col++)
            {
                int a = glyph.Image[src + col];
                if (a == 255)
                {
                    dstRow[x + col] = color;
                }
                else if (a != 0)
                {
                    uint under = dstRow[x + col];
                    int r = ((sR * a) + ((byte)(under >> 16) * (255 - a)) + 127) / 255;
                    int g = ((sG * a) + ((byte)(under >> 8) * (255 - a)) + 127) / 255;
                    int b = ((sB * a) + ((byte)under * (255 - a)) + 127) / 255;
                    dstRow[x + col] = Surface32.Pack((byte)r, (byte)g, (byte)b);
                }
            }
        }
    }

    /// <summary>getStringWidth: the advances plus the kerning between neighbouring characters.</summary>
    public int GetStringWidth(string str)
    {
        int space = 0;
        int last = 0;
        foreach (var rune in str.EnumerateRunes())
        {
            int cur = rune.Value;
            space += GetCharWidth(cur) + GetKerningOffset(last, cur);
            last = cur;
        }

        return space;
    }

    /// <summary>The cached glyph, rendering it first if it is not (assureCached).</summary>
    private Glyph? Find(int chr)
    {
        if (_glyphs.TryGetValue(chr, out var glyph))
        {
            return glyph;
        }

        if (chr == 0)
        {
            return null;
        }

        glyph = CacheGlyph(chr);
        _glyphs[chr] = glyph;
        return glyph;
    }

    /// <summary>cacheGlyph: FT_Get_Char_Index, FT_Load_Glyph and FT_Render_Glyph.</summary>
    private Glyph? CacheGlyph(int chr)
    {
        int slot = _file.GlyphIndex(chr);
        if (slot == 0)
        {
            return null;
        }

        TrueTypeFontOutline outline;
        try
        {
            outline = TrueTypeFontOutline.Load(_file, slot, _xScale, _yScale, _hinted);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }

        int advance = outline.Advance;

        // full (monochrome) hinting takes the advance from 'hdmx' when there is one
        if (_hinted && _monochrome && !_file.IsFixedPitch && _file.DeviceAdvance(_ppem, slot) is int device)
        {
            advance = device * 64;
        }

        // monochrome drop-out control: the Liberation fonts' instructions select smart drop-outs
        // excluding stubs (SCANCTRL 0x190, SCANTYPE 5: FT_OUTLINE_SMART_DROPOUTS) up to 144 ppem;
        // FreeType uses simple drop-outs excluding stubs for an unhinted glyph
        var bitmap = TrueTypeFontRasterizer.Render(outline, _monochrome, _ppem, _hinted ? 5 : 1);
        return new Glyph(bitmap.Pixels, bitmap.Width, bitmap.Rows, bitmap.Left, Ascent - bitmap.Top, Ceil26Dot6(advance), slot);
    }

    /// <summary>computePointSize: the point size for a cell height, or the size itself.</summary>
    private static int ComputePointSize(TrueTypeFontFile file, int size, TtfSizeMode sizeMode)
    {
        if (sizeMode == TtfSizeMode.Character)
        {
            return size;
        }

        int pointSize = file.VdmxPointSize(size);
        if (pointSize == 0)
        {
            pointSize = ComputePointSizeFromHeaders(file, size);
        }

        return pointSize == 0 ? 1 : pointSize;
    }

    /// <summary>computePointSizeFromHeaders: unitsPerEm * height over the Windows (or hhea) ascent and descent, rounded.</summary>
    private static int ComputePointSizeFromHeaders(TrueTypeFontFile file, int height)
    {
        if (file.HasOs2 && file.WinAscent + file.WinDescent != 0)
        {
            return DivRoundToNearest(file.UnitsPerEm * height, file.WinAscent + file.WinDescent);
        }

        // hhea's descender is negative, and ScummVM adds it as it is
        if (file.HheaAscender + file.HheaDescender != 0)
        {
            return DivRoundToNearest(file.UnitsPerEm * height, file.HheaAscender + file.HheaDescender);
        }

        return 0;
    }

    private static int DivRoundToNearest(int dividend, int divisor) => (dividend + divisor / 2) / divisor;

    /// <summary>TTFFont::Glyph: the 8-bit coverage image, its offset from the cell's top-left, the advance and the glyph index.</summary>
    private sealed record Glyph(byte[] Image, int Width, int Height, int XOffset, int YOffset, int Advance, int Slot);
}
