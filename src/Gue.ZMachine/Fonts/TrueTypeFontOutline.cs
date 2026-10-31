using System.Buffers.Binary;
using static Gue.ZMachine.Fonts.TrueTypeFontMath;

namespace Gue.ZMachine.Fonts;

/// <summary>
/// A glyph's outline in 26.6 pixels, as FreeType's TrueType loader (<c>ttgload.c</c>) hands it to
/// the renderer: the points of the simple glyph, or of every component of a composite one, scaled
/// with <c>FT_MulFix</c>, transformed and offset per component, and moved so that the left phantom
/// point is the origin. The bytecode is not run, so the outline is the unhinted one; what hinting
/// does to the phantom points (the advance) and to component offsets is applied.
/// </summary>
internal sealed class TrueTypeFontOutline
{
    // ttgload.c's composite flags
    private const int Arg1And2AreWords = 0x0001;
    private const int ArgsAreXYValues = 0x0002;
    private const int RoundXYToGrid = 0x0004;
    private const int WeHaveAScale = 0x0008;
    private const int MoreComponents = 0x0020;
    private const int WeHaveAnXAndYScale = 0x0040;
    private const int WeHaveATwoByTwo = 0x0080;
    private const int UseMyMetrics = 0x0200;
    private const int ScaledComponentOffset = 0x0800;

    // TT_MAX_COMPOSITE_RECURSE
    private const int MaxRecursion = 5;

    private readonly TrueTypeFontFile _file;
    private readonly int _xScale;
    private readonly int _yScale;
    private readonly bool _hinted;

    private TrueTypeFontOutline(TrueTypeFontFile file, int xScale, int yScale, bool hinted)
    {
        _file = file;
        _xScale = xScale;
        _yScale = yScale;
        _hinted = hinted;
    }

    public List<int> X { get; } = [];

    public List<int> Y { get; } = [];

    public List<bool> OnCurve { get; } = [];

    /// <summary>The index of each contour's last point.</summary>
    public List<int> ContourEnds { get; } = [];

    /// <summary>The advance in 26.6 pixels: slot->advance.x.</summary>
    public int Advance { get; private set; }

    /// <summary>
    /// FT_Load_Glyph on a TrueType glyph. With <paramref name="hinted"/> the phantom points are
    /// rounded to the pixel grid (so the advance is whole pixels, as FT_LOAD_TARGET_NORMAL gives)
    /// and so are the vertical offsets of components with ROUND_XY_TO_GRID; without it the result is
    /// FT_LOAD_NO_HINTING's.
    /// </summary>
    public static TrueTypeFontOutline Load(TrueTypeFontFile file, int glyph, int xScale, int yScale, bool hinted)
    {
        var outline = new TrueTypeFontOutline(file, xScale, yScale, hinted);
        var (pp1, pp2) = outline.LoadGlyph(glyph, 0);
        if (hinted)
        {
            pp1 = PixRound(pp1);
            pp2 = PixRound(pp2);
        }

        // "translate array so that (0,0) is the glyph's origin"
        if (pp1 != 0)
        {
            for (int i = 0; i < outline.X.Count; i++)
            {
                outline.X[i] -= pp1;
            }
        }

        // compute_glyph_metrics, then ft_glyphslot_grid_fit_metrics' rounding of a hinted advance
        int advance = pp2 - pp1;
        outline.Advance = hinted ? PixRound(advance) : advance;
        return outline;
    }

    /// <summary>Appends the glyph's points; returns its scaled phantom points pp1.x and pp2.x.</summary>
    private (int Pp1, int Pp2) LoadGlyph(int glyph, int depth)
    {
        var (advance, lsb) = _file.HorizontalMetrics(glyph);
        var data = _file.GlyphData(glyph);
        if (data.Length < 10)
        {
            // an empty glyph: the bounding box is all zero (tt_loader_set_pp)
            return (MulFix(-lsb, _xScale), MulFix(-lsb + advance, _xScale));
        }

        int contours = BinaryPrimitives.ReadInt16BigEndian(data);
        int xMin = BinaryPrimitives.ReadInt16BigEndian(data[2..]);
        int pp1 = MulFix(xMin - lsb, _xScale);
        int pp2 = MulFix(xMin - lsb + advance, _xScale);
        if (contours > 0)
        {
            LoadSimple(data, contours);
        }
        else if (contours < 0 && depth < MaxRecursion)
        {
            var (myPp1, myPp2) = LoadComposite(data, depth);
            if (myPp1 is int p1 && myPp2 is int p2)
            {
                pp1 = p1;
                pp2 = p2;
            }
        }

        return (pp1, pp2);
    }

    private void LoadSimple(ReadOnlySpan<byte> data, int contours)
    {
        int p = 10;
        int basePoint = X.Count;
        int points = 0;
        for (int i = 0; i < contours; i++)
        {
            int end = BinaryPrimitives.ReadUInt16BigEndian(data[p..]);
            p += 2;
            ContourEnds.Add(basePoint + end);
            points = end + 1;
        }

        int instructions = BinaryPrimitives.ReadUInt16BigEndian(data[p..]);
        p += 2 + instructions;

        var flags = new byte[points];
        for (int i = 0; i < points;)
        {
            byte flag = data[p++];
            flags[i++] = flag;
            if ((flag & 8) != 0)
            {
                int repeat = data[p++];
                while (repeat-- > 0 && i < points)
                {
                    flags[i++] = flag;
                }
            }
        }

        var xs = new int[points];
        int x = 0;
        for (int i = 0; i < points; i++)
        {
            byte flag = flags[i];
            if ((flag & 2) != 0)
            {
                int dx = data[p++];
                x += (flag & 16) != 0 ? dx : -dx;
            }
            else if ((flag & 16) == 0)
            {
                x += BinaryPrimitives.ReadInt16BigEndian(data[p..]);
                p += 2;
            }

            xs[i] = x;
        }

        int y = 0;
        for (int i = 0; i < points; i++)
        {
            byte flag = flags[i];
            if ((flag & 4) != 0)
            {
                int dy = data[p++];
                y += (flag & 32) != 0 ? dy : -dy;
            }
            else if ((flag & 32) == 0)
            {
                y += BinaryPrimitives.ReadInt16BigEndian(data[p..]);
                p += 2;
            }

            X.Add(MulFix(xs[i], _xScale));
            Y.Add(MulFix(y, _yScale));
            OnCurve.Add((flags[i] & 1) != 0);
        }
    }

    // TT_Load_Composite_Glyph and TT_Process_Composite_Component; the result is the phantom points
    // of a USE_MY_METRICS component, if there is one
    private (int? Pp1, int? Pp2) LoadComposite(ReadOnlySpan<byte> data, int depth)
    {
        int startPoint = X.Count;
        int? myPp1 = null, myPp2 = null;
        int p = 10;
        int flags;
        do
        {
            flags = BinaryPrimitives.ReadUInt16BigEndian(data[p..]);
            int glyph = BinaryPrimitives.ReadUInt16BigEndian(data[(p + 2)..]);
            p += 4;
            int arg1, arg2;
            if ((flags & Arg1And2AreWords) != 0)
            {
                arg1 = BinaryPrimitives.ReadInt16BigEndian(data[p..]);
                arg2 = BinaryPrimitives.ReadInt16BigEndian(data[(p + 2)..]);
                p += 4;
            }
            else
            {
                arg1 = (sbyte)data[p];
                arg2 = (sbyte)data[p + 1];
                p += 2;
            }

            if ((flags & ArgsAreXYValues) == 0)
            {
                // point numbers are unsigned
                arg1 = (flags & Arg1And2AreWords) != 0 ? (ushort)arg1 : (byte)arg1;
                arg2 = (flags & Arg1And2AreWords) != 0 ? (ushort)arg2 : (byte)arg2;
            }

            // 2.14 values as 16.16
            int xx = 0x10000, xy = 0, yx = 0, yy = 0x10000;
            if ((flags & WeHaveAScale) != 0)
            {
                xx = yy = BinaryPrimitives.ReadInt16BigEndian(data[p..]) * 4;
                p += 2;
            }
            else if ((flags & WeHaveAnXAndYScale) != 0)
            {
                xx = BinaryPrimitives.ReadInt16BigEndian(data[p..]) * 4;
                yy = BinaryPrimitives.ReadInt16BigEndian(data[(p + 2)..]) * 4;
                p += 4;
            }
            else if ((flags & WeHaveATwoByTwo) != 0)
            {
                xx = BinaryPrimitives.ReadInt16BigEndian(data[p..]) * 4;
                yx = BinaryPrimitives.ReadInt16BigEndian(data[(p + 2)..]) * 4;
                xy = BinaryPrimitives.ReadInt16BigEndian(data[(p + 4)..]) * 4;
                yy = BinaryPrimitives.ReadInt16BigEndian(data[(p + 6)..]) * 4;
                p += 8;
            }

            int componentStart = X.Count;
            var (pp1, pp2) = LoadGlyph(glyph, depth + 1);
            if ((flags & UseMyMetrics) != 0)
            {
                myPp1 = pp1;
                myPp2 = pp2;
            }

            bool haveScale = (flags & (WeHaveAScale | WeHaveAnXAndYScale | WeHaveATwoByTwo)) != 0;
            if (haveScale)
            {
                for (int i = componentStart; i < X.Count; i++)
                {
                    // FT_Vector_Transform
                    int x = X[i], y = Y[i];
                    X[i] = MulFix(x, xx) + MulFix(y, xy);
                    Y[i] = MulFix(x, yx) + MulFix(y, yy);
                }
            }

            int dx, dy;
            if ((flags & ArgsAreXYValues) == 0)
            {
                // match the component's arg2-th point to the composite's arg1-th
                int k = startPoint + arg1;
                int l = componentStart + arg2;
                if (k >= X.Count || l >= X.Count)
                {
                    throw new InvalidDataException("Bad composite anchor point");
                }

                dx = X[k] - X[l];
                dy = Y[k] - Y[l];
            }
            else
            {
                dx = arg1;
                dy = arg2;
                if (dx != 0 || dy != 0)
                {
                    // FreeType's default is the Microsoft one: unscaled unless the flag says otherwise
                    if (haveScale && (flags & ScaledComponentOffset) != 0)
                    {
                        dx = MulFix(dx, Hypot(xx, xy));
                        dy = MulFix(dy, Hypot(yy, yx));
                    }

                    dx = MulFix(dx, _xScale);
                    dy = MulFix(dy, _yScale);

                    // the v40 interpreter rounds only the vertical offset
                    if (_hinted && (flags & RoundXYToGrid) != 0)
                    {
                        dy = PixRound(dy);
                    }
                }
            }

            if (dx != 0 || dy != 0)
            {
                for (int i = componentStart; i < X.Count; i++)
                {
                    X[i] += dx;
                    Y[i] += dy;
                }
            }
        }
        while ((flags & MoreComponents) != 0);

        return (myPp1, myPp2);
    }

    private static int Hypot(int a, int b) => (int)Math.Round(Math.Sqrt((double)a * a + (double)b * b));
}
