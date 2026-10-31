namespace Gue.ZMachine.Fonts;

/// <summary>
/// Turns a <see cref="TrueTypeFontOutline"/> into the 8-bit coverage bitmap FT_Render_Glyph gives:
/// the bitmap box from <c>ft_glyphslot_preset_bitmap</c>, then either a port of FreeType's smooth
/// rasterizer (<c>ftgrays.c</c>: exact cell area and cover over the outline flattened by its conic
/// forward differencing, non-zero fill) or, for monochrome, a port of its black-and-white
/// rasterizer (<see cref="TrueTypeFontMonoRasterizer"/>, <c>ftraster.c</c>, with drop-out control).
/// </summary>
internal static class TrueTypeFontRasterizer
{
    // ftgrays.c's precision: 24.8 subpixels
    private const int PixelBits = 8;
    private const int OnePixel = 1 << PixelBits;

    /// <summary>A rendered glyph: FT_GlyphSlot's bitmap_left, bitmap_top and bitmap, top row first.</summary>
    public readonly record struct Bitmap(int Left, int Top, int Width, int Rows, byte[] Pixels);

    /// <summary>
    /// FT_Render_Glyph in FT_RENDER_MODE_NORMAL, or MONO with the given ppem (below 24 the
    /// outline is converted in high precision) and drop-out mode (ftraster's dropOutControl).
    /// </summary>
    public static Bitmap Render(TrueTypeFontOutline outline, bool monochrome, int ppem = 0, int dropOutMode = 0)
    {
        var (left, top, width, rows) = PresetBitmap(outline, monochrome);
        var pixels = new byte[width * rows];
        if (width > 0 && rows > 0 && outline.X.Count > 0)
        {
            // move the outline so that the bitmap's bottom-left corner is the origin
            int xShift = -left * 64, yShift = (rows - top) * 64;
            if (monochrome)
            {
                new TrueTypeFontMonoRasterizer(width, rows, ppem < 24, dropOutMode).Render(outline, xShift, yShift, pixels);
            }
            else
            {
                new GrayRaster(width, rows).Render(outline, xShift, yShift, pixels);
            }
        }

        return new Bitmap(left, top, width, rows, pixels);
    }

    /// <summary>ft_glyphslot_preset_bitmap: the pixel box of the outline's control box.</summary>
    public static (int Left, int Top, int Width, int Rows) PresetBitmap(TrueTypeFontOutline outline, bool monochrome)
    {
        // FT_Outline_Get_CBox, all zero for an empty outline
        int xMin = 0, yMin = 0, xMax = 0, yMax = 0;
        for (int i = 0; i < outline.X.Count; i++)
        {
            int x = outline.X[i], y = outline.Y[i];
            if (i == 0)
            {
                xMin = xMax = x;
                yMin = yMax = y;
                continue;
            }

            xMin = Math.Min(xMin, x);
            xMax = Math.Max(xMax, x);
            yMin = Math.Min(yMin, y);
            yMax = Math.Max(yMax, y);
        }

        // the rough pixel box, and what is left over
        int pxMin = xMin >> 6, pyMin = yMin >> 6, pxMax = xMax >> 6, pyMax = yMax >> 6;
        int cxMin = xMin & 63, cyMin = yMin & 63, cxMax = xMax & 63, cyMax = yMax & 63;
        if (monochrome)
        {
            // asymmetric rounding so that a pixel's centre is always included, and a box that
            // collapsed gets the pixel covering most of the outline
            pxMin += (cxMin + 31) >> 6;
            pxMax += (cxMax + 32) >> 6;
            if (pxMin == pxMax)
            {
                if (((cxMin + 31) & 63) - 31 + ((cxMax + 32) & 63) - 32 < 0)
                {
                    pxMin--;
                }
                else
                {
                    pxMax++;
                }
            }

            pyMin += (cyMin + 31) >> 6;
            pyMax += (cyMax + 32) >> 6;
            if (pyMin == pyMax)
            {
                if (((cyMin + 31) & 63) - 31 + ((cyMax + 32) & 63) - 32 < 0)
                {
                    pyMin--;
                }
                else
                {
                    pyMax++;
                }
            }
        }
        else
        {
            pxMin += cxMin >> 6;
            pyMin += cyMin >> 6;
            pxMax += (cxMax + 63) >> 6;
            pyMax += (cyMax + 63) >> 6;
        }

        return (pxMin, pyMax, pxMax - pxMin, pyMax - pyMin);
    }

    /// <summary>
    /// FT_Outline_Decompose: the outline as move/line/conic calls, with the implied on-curve point
    /// between two off-curve ones (a C division, so truncated towards zero).
    /// </summary>
    internal static void Decompose(TrueTypeFontOutline outline, int xShift, int yShift, IOutlineSink sink)
    {
        var xs = outline.X;
        var ys = outline.Y;
        var on = outline.OnCurve;
        int first = 0;
        foreach (int last in outline.ContourEnds)
        {
            if (last < first || last >= xs.Count)
            {
                first = last + 1;
                continue;
            }

            int startX = xs[first] + xShift, startY = ys[first] + yShift;
            int lastX = xs[last] + xShift, lastY = ys[last] + yShift;
            int point = first;
            int limit = last;
            if (!on[first])
            {
                if (on[last])
                {
                    // start at the last point if it is on the curve
                    startX = lastX;
                    startY = lastY;
                    limit--;
                }
                else
                {
                    // both first and last are off: start at their middle
                    startX = (startX + lastX) / 2;
                    startY = (startY + lastY) / 2;
                }

                point--;
            }

            sink.MoveTo(startX, startY);
            bool closed = false;
            while (point < limit)
            {
                point++;
                int x = xs[point] + xShift, y = ys[point] + yShift;
                if (on[point])
                {
                    sink.LineTo(x, y);
                    continue;
                }

                int controlX = x, controlY = y;
                while (true)
                {
                    if (point < limit)
                    {
                        point++;
                        int vx = xs[point] + xShift, vy = ys[point] + yShift;
                        if (on[point])
                        {
                            sink.ConicTo(controlX, controlY, vx, vy);
                            break;
                        }

                        sink.ConicTo(controlX, controlY, (controlX + vx) / 2, (controlY + vy) / 2);
                        controlX = vx;
                        controlY = vy;
                        continue;
                    }

                    sink.ConicTo(controlX, controlY, startX, startY);
                    closed = true;
                    break;
                }

                if (closed)
                {
                    break;
                }
            }

            if (!closed)
            {
                sink.LineTo(startX, startY);
            }

            first = last + 1;
        }
    }

    internal interface IOutlineSink
    {
        void MoveTo(int x, int y);

        void LineTo(int x, int y);

        void ConicTo(int controlX, int controlY, int x, int y);
    }

    /// <summary>
    /// ftgrays.c: each cell (pixel) gathers the cover (signed height) and area of the edges crossing
    /// it, in 24.8 subpixels; a sweep along each row turns the running cover and the cell's area into
    /// the coverage. This is FreeType 2.13's line walker (with the 64-bit reciprocal divisions) and
    /// forward-differenced conics; on the Liberation fonts it gives FreeType 2.13's unhinted bitmaps bit for bit.
    /// </summary>
    private sealed class GrayRaster(int width, int rows) : IOutlineSink
    {
        // columns -1 .. width - 1; cells left of the bitmap gather in column -1
        private readonly int _stride = width + 1;
        private readonly int[] _cover = new int[(width + 1) * rows];
        private readonly long[] _area = new long[(width + 1) * rows];
        private int _cell = -1;
        private long _x;
        private long _y;

        public void Render(TrueTypeFontOutline outline, int xShift, int yShift, byte[] pixels)
        {
            Decompose(outline, xShift, yShift, this);

            // gray_sweep with the non-zero fill rule
            for (int ey = 0; ey < rows; ey++)
            {
                int row = (rows - 1 - ey) * width;
                long cover = 0;
                for (int ex = -1; ex < width; ex++)
                {
                    int index = ey * _stride + ex + 1;
                    cover += (long)_cover[index] * (OnePixel * 2);
                    long area = cover - _area[index];
                    if (ex >= 0 && area != 0)
                    {
                        pixels[row + ex] = Coverage(area);
                    }
                }
            }
        }

        // FT_FILL_RULE for non-zero winding
        private static byte Coverage(long area)
        {
            int coverage = (int)(area >> (PixelBits * 2 + 1 - 8));
            if (coverage < 0)
            {
                coverage = ~coverage;
            }

            return (byte)Math.Min(coverage, 255);
        }

        private static long Upscale(int x) => (long)x << (PixelBits - 6);

        private static int Trunc(long x) => (int)(x >> PixelBits);

        private static int Fract(long x) => (int)(x & (OnePixel - 1));

        public void MoveTo(int x, int y)
        {
            _x = Upscale(x);
            _y = Upscale(y);
            SetCell(Trunc(_x), Trunc(_y));
        }

        public void LineTo(int x, int y) => RenderLine(Upscale(x), Upscale(y));

        public void ConicTo(int controlX, int controlY, int x, int y)
        {
            // gray_render_conic: forward differencing in 32.32 over 2^shift steps, enough steps
            // that each deviates from the curve by at most a quarter pixel
            long p0x = _x, p0y = _y;
            long p1x = Upscale(controlX), p1y = Upscale(controlY);
            long p2x = Upscale(x), p2y = Upscale(y);

            // short-cut the arc that misses the bitmap's rows
            if ((Trunc(p0y) >= rows && Trunc(p1y) >= rows && Trunc(p2y) >= rows)
                || (Trunc(p0y) < 0 && Trunc(p1y) < 0 && Trunc(p2y) < 0))
            {
                _x = p2x;
                _y = p2y;
                return;
            }

            long bx = p1x - p0x, by = p1y - p0y;
            long ax = p2x - p1x - bx, ay = p2y - p1y - by;
            long dx = Math.Max(Math.Abs(ax), Math.Abs(ay));
            if (dx <= OnePixel / 4)
            {
                RenderLine(p2x, p2y);
                return;
            }

            int shift = 0;
            do
            {
                dx >>= 2;
                shift++;
            }
            while (dx > OnePixel / 4);

            long rx = ax << (33 - 2 * shift), ry = ay << (33 - 2 * shift);
            long qx = (bx << (33 - shift)) + (ax << (32 - 2 * shift));
            long qy = (by << (33 - shift)) + (ay << (32 - 2 * shift));
            long px = p0x << 32, py = p0y << 32;
            for (int count = 1 << shift; count > 0; count--)
            {
                px += qx;
                py += qy;
                qx += rx;
                qy += ry;
                RenderLine(px >> 32, py >> 32);
            }
        }

        private void SetCell(int ex, int ey)
        {
            if (ey >= rows || ey < 0 || ex >= width)
            {
                _cell = -1;
                return;
            }

            _cell = ey * _stride + Math.Max(ex, -1) + 1;
        }

        private void Add(long cover, long area)
        {
            if (_cell >= 0)
            {
                _cover[_cell] += (int)cover;
                _area[_cell] += area;
            }
        }

        // FT_UDIVPREP and FT_UDIV with a 64-bit long: division by multiplying with a reciprocal
        private static long Reciprocal(bool needed, long b) => needed ? (long)(ulong.MaxValue >> PixelBits) / b : 0;

        private static int UDiv(long a, long reciprocal) => (int)(((ulong)a * (ulong)reciprocal) >> (64 - PixelBits));

        private void RenderLine(long toX, long toY)
        {
            int ex1 = Trunc(_x), ex2 = Trunc(toX), ey1 = Trunc(_y), ey2 = Trunc(toY);

            // vertical clipping
            if ((ey1 >= rows && ey2 >= rows) || (ey1 < 0 && ey2 < 0))
            {
                _x = toX;
                _y = toY;
                return;
            }

            int fx1 = Fract(_x), fy1 = Fract(_y), fx2, fy2;
            long dx = toX - _x, dy = toY - _y;

            if (ex1 == ex2 && ey1 == ey2)
            {
                // inside one cell
            }
            else if (dy == 0)
            {
                // any horizontal line
                SetCell(ex2, ey2);
                _x = toX;
                _y = toY;
                return;
            }
            else if (dx == 0)
            {
                if (dy > 0)
                {
                    // vertical line up
                    do
                    {
                        fy2 = OnePixel;
                        Add(fy2 - fy1, (long)(fy2 - fy1) * fx1 * 2);
                        fy1 = 0;
                        ey1++;
                        SetCell(ex1, ey1);
                    }
                    while (ey1 != ey2);
                }
                else
                {
                    // vertical line down
                    do
                    {
                        fy2 = 0;
                        Add(fy2 - fy1, (long)(fy2 - fy1) * fx1 * 2);
                        fy1 = OnePixel;
                        ey1--;
                        SetCell(ex1, ey1);
                    }
                    while (ey1 != ey2);
                }
            }
            else
            {
                // any other line: prod says which side of the cell the line leaves by
                long prod = dx * fy1 - dy * fx1;
                long dxR = Reciprocal(ex1 != ex2, dx);
                long dyR = Reciprocal(ey1 != ey2, dy);
                do
                {
                    if (prod - dx * OnePixel > 0 && prod <= 0)
                    {
                        // left
                        fx2 = 0;
                        fy2 = UDiv(-prod, -dxR);
                        prod -= dy * OnePixel;
                        Add(fy2 - fy1, (long)(fy2 - fy1) * (fx1 + fx2));
                        fx1 = OnePixel;
                        fy1 = fy2;
                        ex1--;
                    }
                    else if (prod - dx * OnePixel + dy * OnePixel > 0 && prod - dx * OnePixel <= 0)
                    {
                        // up
                        prod -= dx * OnePixel;
                        fx2 = UDiv(-prod, dyR);
                        fy2 = OnePixel;
                        Add(fy2 - fy1, (long)(fy2 - fy1) * (fx1 + fx2));
                        fx1 = fx2;
                        fy1 = 0;
                        ey1++;
                    }
                    else if (prod + dy * OnePixel >= 0 && prod - dx * OnePixel + dy * OnePixel <= 0)
                    {
                        // right
                        prod += dy * OnePixel;
                        fx2 = OnePixel;
                        fy2 = UDiv(prod, dxR);
                        Add(fy2 - fy1, (long)(fy2 - fy1) * (fx1 + fx2));
                        fx1 = 0;
                        fy1 = fy2;
                        ex1++;
                    }
                    else
                    {
                        // down
                        fx2 = UDiv(prod, -dyR);
                        fy2 = 0;
                        prod += dx * OnePixel;
                        Add(fy2 - fy1, (long)(fy2 - fy1) * (fx1 + fx2));
                        fx1 = fx2;
                        fy1 = OnePixel;
                        ey1--;
                    }

                    SetCell(ex1, ey1);
                }
                while (ex1 != ex2 || ey1 != ey2);
            }

            fx2 = Fract(toX);
            fy2 = Fract(toY);
            Add(fy2 - fy1, (long)(fy2 - fy1) * (fx1 + fx2));

            _x = toX;
            _y = toY;
        }
    }
}
