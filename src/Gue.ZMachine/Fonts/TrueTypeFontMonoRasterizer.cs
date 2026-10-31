namespace Gue.ZMachine.Fonts;

/// <summary>
/// A port of FreeType's black-and-white rasterizer (<c>ftraster.c</c>, 2.13): the outline is cut
/// into y-monotonic profiles that record where they cross each scanline through the pixel
/// centres; a sweep pairs rising and falling profiles and sets the pixels whose centres lie
/// between them. Where a pair passes between two centres without covering one (a stroke thinner
/// than a pixel), drop-out control sets one of the two pixels, and a second, horizontal sweep does
/// the same for strokes that slip between two rows.
/// </summary>
/// <remarks>
/// The drop-out modes are ftraster's: 0 simple including stubs, 1 simple excluding stubs, 4 and 5
/// the smart variants, 2 none. A hinted TrueType glyph gets the mode its instructions select
/// (SCANTYPE; 5 for the Liberation fonts), an unhinted one mode 1.
/// </remarks>
internal sealed class TrueTypeFontMonoRasterizer
{
    // profile flags (the low three bits are the drop-out mode)
    private const int FlowUp = 0x08;
    private const int OvershootTop = 0x10;
    private const int OvershootBottom = 0x20;

    private const int PixelBits = 6;

    private readonly int _width;
    private readonly int _rows;
    private readonly int _dropOutControl;
    private readonly int _precisionBits;
    private readonly int _precision;
    private readonly int _precisionHalf;
    private readonly int _precisionScale;
    private readonly int _precisionStep;
    private readonly int _precisionJitter;

    // the conversion state
    private readonly List<long> _buffer = [];
    private readonly List<Profile> _profiles = [];
    private readonly SortedSet<int> _turns = [];
    private readonly long[] _arcX = new long[256];
    private readonly long[] _arcY = new long[256];
    private int _arc;
    private int _top;
    private Profile? _fProfile;
    private Profile _cProfile = new();
    private Profile? _gProfile;
    private State _state;
    private bool _fresh;
    private bool _joint;
    private long _lastX;
    private long _lastY;
    private long _minY;
    private long _maxY;

    // the sweep
    private bool _horizontal;
    private byte[] _pixels = [];

    public TrueTypeFontMonoRasterizer(int width, int rows, bool highPrecision, int dropOutControl)
    {
        _width = width;
        _rows = rows;
        _dropOutControl = dropOutControl;

        // Set_High_Precision
        if (highPrecision)
        {
            _precisionBits = 12;
            _precisionStep = 256;
            _precisionJitter = 30;
        }
        else
        {
            _precisionBits = 6;
            _precisionStep = 32;
            _precisionJitter = 2;
        }

        _precision = 1 << _precisionBits;
        _precisionHalf = _precision >> 1;
        _precisionScale = _precision >> PixelBits;
    }

    private enum State
    {
        Unknown,
        Ascending,
        Descending,
    }

    /// <summary>Render_Glyph: the vertical sweep, then the horizontal one for drop-outs.</summary>
    public void Render(TrueTypeFontOutline outline, int xShift, int yShift, byte[] pixels)
    {
        _pixels = pixels;
        RenderSinglePass(outline, xShift, yShift, flipped: false, _rows - 1);
        if (_dropOutControl != 2)
        {
            RenderSinglePass(outline, xShift, yShift, flipped: true, _width - 1);
        }
    }

    private void RenderSinglePass(TrueTypeFontOutline outline, int xShift, int yShift, bool flipped, int yMax)
    {
        _horizontal = flipped;
        _minY = 0;
        _maxY = (long)yMax * _precision;
        ConvertGlyph(outline, xShift, yShift, flipped);
        if (_fProfile is not null)
        {
            DrawSweep();
        }
    }

    private long Floor(long x) => x & -_precision;

    private long Ceiling(long x) => (x + _precision - 1) & -_precision;

    private int Trunc(long x) => (int)(x >> _precisionBits);

    private long Frac(long x) => x & (_precision - 1);

    // the coordinates are moved half a pixel down and left, so pixel centres are on the grid
    private long Scaled(int x) => (long)x * _precisionScale - _precisionHalf;

    private bool IsBottomOvershoot(long x) => Ceiling(x) - x >= _precisionHalf;

    private bool IsTopOvershoot(long x) => x - Floor(x) >= _precisionHalf;

    private static long MulDiv(long a, long b, long c) => TrueTypeFontMath.MulDiv(a, b, c);

    // FT_MulDiv_No_Round
    private static long MulDivNoRound(long a, long b, long c)
    {
        bool negative = (a < 0) != (b < 0) != (c < 0);
        long d = c != 0 ? Math.Abs(a) * Math.Abs(b) / Math.Abs(c) : 0x7FFFFFFF;
        return negative ? -d : d;
    }

    private void Push(long x)
    {
        if (_top < _buffer.Count)
        {
            _buffer[_top] = x;
        }
        else
        {
            _buffer.Add(x);
        }

        _top++;
    }

    private void NewProfile(State state, bool overshoot)
    {
        if (_fProfile is null)
        {
            _cProfile = new Profile();
            _fProfile = _cProfile;
        }

        _cProfile.Start = 0;
        _cProfile.Height = 0;
        _cProfile.Offset = _top;
        _cProfile.Next = null;
        _cProfile.Flags = _dropOutControl;
        if (state == State.Ascending)
        {
            _cProfile.Flags |= FlowUp;
            if (overshoot)
            {
                _cProfile.Flags |= OvershootBottom;
            }
        }
        else if (overshoot)
        {
            _cProfile.Flags |= OvershootTop;
        }

        _gProfile ??= _cProfile;
        _state = state;
        _fresh = true;
        _joint = false;
    }

    private void EndProfile(bool overshoot)
    {
        int height = _top - _cProfile.Offset;
        if (height < 0)
        {
            throw new InvalidDataException("Negative profile height");
        }

        if (height > 0)
        {
            _cProfile.Height = height;
            if (overshoot)
            {
                _cProfile.Flags |= (_cProfile.Flags & FlowUp) != 0 ? OvershootTop : OvershootBottom;
            }

            var old = _cProfile;
            _profiles.Add(old);
            _cProfile = new Profile { Offset = _top };
            old.Next = _cProfile;
        }

        _joint = false;
    }

    private void InsertYTurn(int y) => _turns.Add(y);

    /// <summary>Line_Up: the line's x at each scanline from y1 up to y2, within the band.</summary>
    private void LineUp(long x1, long y1, long x2, long y2, long miny, long maxy)
    {
        long dx = x2 - x1, dy = y2 - y1;
        if (dy <= 0 || y2 < miny || y1 > maxy)
        {
            return;
        }

        int e1, e2;
        long f1, f2;
        if (y1 < miny)
        {
            x1 += MulDiv(dx, miny - y1, dy);
            e1 = Trunc(miny);
            f1 = 0;
        }
        else
        {
            e1 = Trunc(y1);
            f1 = Frac(y1);
        }

        if (y2 > maxy)
        {
            e2 = Trunc(maxy);
            f2 = 0;
        }
        else
        {
            e2 = Trunc(y2);
            f2 = Frac(y2);
        }

        if (f1 > 0)
        {
            if (e1 == e2)
            {
                return;
            }

            x1 += MulDiv(dx, _precision - f1, dy);
            e1++;
        }
        else if (_joint)
        {
            _top--;
            _joint = false;
        }

        _joint = f2 == 0;
        if (_fresh)
        {
            _cProfile.Start = e1;
            _fresh = false;
        }

        int size = e2 - e1 + 1;
        long ix, rx;
        if (dx > 0)
        {
            ix = MulDivNoRound(_precision, dx, dy);
            rx = _precision * dx % dy;
            dx = 1;
        }
        else
        {
            ix = -MulDivNoRound(_precision, -dx, dy);
            rx = _precision * -dx % dy;
            dx = -1;
        }

        long ax = -dy;
        while (size-- > 0)
        {
            Push(x1);
            x1 += ix;
            ax += rx;
            if (ax >= 0)
            {
                ax -= dy;
                x1 += dx;
            }
        }
    }

    private void LineDown(long x1, long y1, long x2, long y2, long miny, long maxy)
    {
        bool fresh = _fresh;
        LineUp(x1, -y1, x2, -y2, -maxy, -miny);
        if (fresh && !_fresh)
        {
            _cProfile.Start = -_cProfile.Start;
        }
    }

    // Split_Conic: the arc at _arc (end, control, start) into two, the first half on top
    private void SplitConic(int b)
    {
        _arcX[b + 4] = _arcX[b + 2];
        long a = _arcX[b] + _arcX[b + 1];
        long c = _arcX[b + 1] + _arcX[b + 2];
        _arcX[b + 3] = c >> 1;
        _arcX[b + 2] = (a + c) >> 2;
        _arcX[b + 1] = a >> 1;

        _arcY[b + 4] = _arcY[b + 2];
        a = _arcY[b] + _arcY[b + 1];
        c = _arcY[b + 1] + _arcY[b + 2];
        _arcY[b + 3] = c >> 1;
        _arcY[b + 2] = (a + c) >> 2;
        _arcY[b + 1] = a >> 1;
    }

    /// <summary>Bezier_Up: an ascending conic's x at each scanline, splitting it until each piece is short.</summary>
    private void BezierUp(long miny, long maxy)
    {
        const int degree = 2;
        int arc = _arc;
        long y1 = _arcY[arc + degree];
        long y2 = _arcY[arc];
        if (y2 < miny || y1 > maxy)
        {
            _arc -= degree;
            return;
        }

        long e2 = Floor(y2);
        if (e2 > maxy)
        {
            e2 = maxy;
        }

        long e0 = miny, e;
        if (y1 < miny)
        {
            e = miny;
        }
        else
        {
            e = Ceiling(y1);
            long f1 = Frac(y1);
            e0 = e;
            if (f1 == 0)
            {
                if (_joint)
                {
                    _top--;
                    _joint = false;
                }

                Push(_arcX[arc + degree]);
                e += _precision;
            }
        }

        if (_fresh)
        {
            _cProfile.Start = Trunc(e0);
            _fresh = false;
        }

        if (e2 < e)
        {
            _arc -= degree;
            return;
        }

        int startArc = arc;
        do
        {
            _joint = false;
            y2 = _arcY[arc];
            if (y2 > e)
            {
                y1 = _arcY[arc + degree];
                if (y2 - y1 >= _precisionStep)
                {
                    SplitConic(arc);
                    arc += degree;
                }
                else
                {
                    Push(_arcX[arc + degree] + (_arcX[arc] - _arcX[arc + degree]) * (e - y1) / (y2 - y1));
                    arc -= degree;
                    e += _precision;
                }
            }
            else
            {
                if (y2 == e)
                {
                    _joint = true;
                    Push(_arcX[arc]);
                    e += _precision;
                }

                arc -= degree;
            }
        }
        while (arc >= startArc && e <= e2);

        _arc -= degree;
    }

    private void BezierDown(long miny, long maxy)
    {
        int arc = _arc;
        _arcY[arc] = -_arcY[arc];
        _arcY[arc + 1] = -_arcY[arc + 1];
        _arcY[arc + 2] = -_arcY[arc + 2];
        bool fresh = _fresh;
        BezierUp(-maxy, -miny);
        if (fresh && !_fresh)
        {
            _cProfile.Start = -_cProfile.Start;
        }

        _arcY[arc] = -_arcY[arc];
    }

    private void LineTo(long x, long y)
    {
        // a change of direction ends the profile
        switch (_state)
        {
            case State.Unknown:
                if (y > _lastY)
                {
                    NewProfile(State.Ascending, IsBottomOvershoot(_lastY));
                }
                else if (y < _lastY)
                {
                    NewProfile(State.Descending, IsTopOvershoot(_lastY));
                }

                break;
            case State.Ascending:
                if (y < _lastY)
                {
                    EndProfile(IsTopOvershoot(_lastY));
                    NewProfile(State.Descending, IsTopOvershoot(_lastY));
                }

                break;
            case State.Descending:
                if (y > _lastY)
                {
                    EndProfile(IsBottomOvershoot(_lastY));
                    NewProfile(State.Ascending, IsBottomOvershoot(_lastY));
                }

                break;
        }

        if (_state == State.Ascending)
        {
            LineUp(_lastX, _lastY, x, y, _minY, _maxY);
        }
        else if (_state == State.Descending)
        {
            LineDown(_lastX, _lastY, x, y, _minY, _maxY);
        }

        _lastX = x;
        _lastY = y;
    }

    private void ConicTo(long cx, long cy, long x, long y)
    {
        _arc = 0;
        _arcX[2] = _lastX;
        _arcY[2] = _lastY;
        _arcX[1] = cx;
        _arcY[1] = cy;
        _arcX[0] = x;
        _arcY[0] = y;
        long x3, y3;
        do
        {
            long y1 = _arcY[_arc + 2], y2 = _arcY[_arc + 1];
            y3 = _arcY[_arc];
            x3 = _arcX[_arc];
            long ymin = Math.Min(y1, y3), ymax = Math.Max(y1, y3);
            if (y2 < ymin || y2 > ymax)
            {
                // no single direction: split it
                SplitConic(_arc);
                _arc += 2;
            }
            else if (y1 == y3)
            {
                // flat: drop it
                _arc -= 2;
            }
            else
            {
                var stateBez = y1 < y3 ? State.Ascending : State.Descending;
                if (_state != stateBez)
                {
                    bool o = stateBez == State.Ascending ? IsBottomOvershoot(y1) : IsTopOvershoot(y1);
                    if (_state != State.Unknown)
                    {
                        EndProfile(o);
                    }

                    NewProfile(stateBez, o);
                }

                if (stateBez == State.Ascending)
                {
                    BezierUp(_minY, _maxY);
                }
                else
                {
                    BezierDown(_minY, _maxY);
                }
            }
        }
        while (_arc >= 0);

        _lastX = x3;
        _lastY = y3;
    }

    /// <summary>Decompose_Curve: one contour, in scaled (and for the second pass, transposed) coordinates.</summary>
    private void DecomposeCurve(TrueTypeFontOutline outline, int first, int last, int xShift, int yShift, bool flipped)
    {
        (long X, long Y) Point(int i)
        {
            long x = Scaled(outline.X[i] + xShift), y = Scaled(outline.Y[i] + yShift);
            return flipped ? (y, x) : (x, y);
        }

        var on = outline.OnCurve;
        var start = Point(first);
        var lastPoint = Point(last);
        int point = first, limit = last;
        if (!on[first])
        {
            if (on[last])
            {
                start = lastPoint;
                limit--;
            }
            else
            {
                start = ((start.X + lastPoint.X) / 2, (start.Y + lastPoint.Y) / 2);
            }

            point--;
        }

        _lastX = start.X;
        _lastY = start.Y;
        while (point < limit)
        {
            point++;
            var p = Point(point);
            if (on[point])
            {
                LineTo(p.X, p.Y);
                continue;
            }

            var control = p;
            while (true)
            {
                if (point < limit)
                {
                    point++;
                    var v = Point(point);
                    if (on[point])
                    {
                        ConicTo(control.X, control.Y, v.X, v.Y);
                        break;
                    }

                    ConicTo(control.X, control.Y, (control.X + v.X) / 2, (control.Y + v.Y) / 2);
                    control = v;
                    continue;
                }

                ConicTo(control.X, control.Y, start.X, start.Y);
                return;
            }
        }

        LineTo(start.X, start.Y);
    }

    /// <summary>Convert_Glyph: every contour into profiles, then the table of y turns.</summary>
    private void ConvertGlyph(TrueTypeFontOutline outline, int xShift, int yShift, bool flipped)
    {
        _buffer.Clear();
        _profiles.Clear();
        _turns.Clear();
        _top = 0;
        _fProfile = null;
        _joint = false;
        _fresh = false;
        _cProfile = new Profile { Offset = 0 };

        int first = 0;
        foreach (int last in outline.ContourEnds)
        {
            _state = State.Unknown;
            _gProfile = null;
            if (last >= first && last < outline.X.Count)
            {
                DecomposeCurve(outline, first, last, xShift, yShift, flipped);
            }

            first = last + 1;

            // the contour's last and first profiles meet on a scanline: count it once
            if (Frac(_lastY) == 0 && _lastY >= _minY && _lastY <= _maxY
                && _gProfile is not null && (_gProfile.Flags & FlowUp) == (_cProfile.Flags & FlowUp))
            {
                _top--;
            }

            var lastProfile = _cProfile;
            bool o = _top != _cProfile.Offset && (_cProfile.Flags & FlowUp) != 0
                ? IsTopOvershoot(_lastY)
                : IsBottomOvershoot(_lastY);
            EndProfile(o);
            if (_gProfile is not null)
            {
                lastProfile.Next = _gProfile;
            }
        }

        // Finalize_Profile_Table
        if (_profiles.Count > 1)
        {
            foreach (var p in _profiles)
            {
                int bottom, top;
                if ((p.Flags & FlowUp) != 0)
                {
                    bottom = (int)p.Start;
                    top = (int)(p.Start + p.Height - 1);
                }
                else
                {
                    bottom = (int)(p.Start - p.Height + 1);
                    top = (int)p.Start;
                    p.Start = bottom;
                    p.Offset += p.Height - 1;
                }

                InsertYTurn(bottom);
                InsertYTurn(top + 1);
            }
        }
        else
        {
            _fProfile = null;
        }
    }

    // InsNew: insert after the profiles whose X is not greater
    private static void InsNew(List<Profile> list, Profile profile)
    {
        int i = 0;
        while (i < list.Count && profile.X >= list[i].X)
        {
            i++;
        }

        list.Insert(i, profile);
    }

    // Sort: each profile steps to its next scanline, then the list is ordered by X (stably)
    private void Sort(List<Profile> list)
    {
        foreach (var p in list)
        {
            p.X = _buffer[p.Offset];
            p.Offset += (p.Flags & FlowUp) != 0 ? 1 : -1;
            p.Height--;
        }

        for (int i = 1; i < list.Count; i++)
        {
            var p = list[i];
            int j = i - 1;
            while (j >= 0 && list[j].X > p.X)
            {
                list[j + 1] = list[j];
                j--;
            }

            list[j + 1] = p;
        }
    }

    /// <summary>Draw_Sweep: scanline by scanline, the spans between paired profiles, then the drop-outs.</summary>
    private void DrawSweep()
    {
        var waiting = new List<Profile>();
        var drawLeft = new List<Profile>();
        var drawRight = new List<Profile>();

        int minY = Trunc(_maxY);
        foreach (var p in _profiles)
        {
            minY = Math.Min(minY, (int)p.Start);
            p.X = 0;
            InsNew(waiting, p);
        }

        foreach (var p in waiting)
        {
            p.CountL = (int)(p.Start - minY);
        }

        var turns = new Queue<int>(_turns);
        int y = minY, yHeight = 0;
        if (turns.Count > 0 && turns.Peek() == minY)
        {
            turns.Dequeue();
        }

        while (turns.Count > 0)
        {
            // activate the profiles that start here
            foreach (var p in waiting.ToArray())
            {
                p.CountL -= yHeight;
                if (p.CountL == 0)
                {
                    waiting.Remove(p);
                    InsNew((p.Flags & FlowUp) != 0 ? drawLeft : drawRight, p);
                }
            }

            Sort(drawLeft);
            Sort(drawRight);
            int yChange = turns.Dequeue();
            yHeight = yChange - y;
            while (y < yChange)
            {
                int dropouts = 0;
                for (int i = 0; i < drawLeft.Count && i < drawRight.Count; i++)
                {
                    var left = drawLeft[i];
                    var right = drawRight[i];
                    long x1 = left.X, x2 = right.X;
                    if (x1 > x2)
                    {
                        (x1, x2) = (x2, x1);
                    }

                    long e1 = Floor(x1), e2 = Ceiling(x2);
                    if (x2 - x1 <= _precision && e1 != x1 && e2 != x2 && (e1 > e2 || e2 == e1 + _precision))
                    {
                        if ((left.Flags & 7) != 2)
                        {
                            // a drop-out: mark it for after the spans
                            left.X = x1;
                            right.X = x2;
                            left.CountL = 1;
                            dropouts++;
                        }

                        continue;
                    }

                    SweepSpan(y, x1, x2);
                }

                if (dropouts > 0)
                {
                    for (int i = 0; i < drawLeft.Count && i < drawRight.Count; i++)
                    {
                        var left = drawLeft[i];
                        if (left.CountL != 0)
                        {
                            left.CountL = 0;
                            SweepDrop(y, left.X, drawRight[i].X, left, drawRight[i]);
                        }
                    }
                }

                y++;
                if (y < yChange)
                {
                    Sort(drawLeft);
                    Sort(drawRight);
                }
            }

            drawLeft.RemoveAll(p => p.Height == 0);
            drawRight.RemoveAll(p => p.Height == 0);
        }
    }

    private void SetPixel(int column, int rowFromBottom) => _pixels[(_rows - 1 - rowFromBottom) * _width + column] = 255;

    private bool GetPixel(int column, int rowFromBottom) => _pixels[(_rows - 1 - rowFromBottom) * _width + column] != 0;

    /// <summary>Vertical_Sweep_Span and Horizontal_Sweep_Span.</summary>
    private void SweepSpan(int y, long x1, long x2)
    {
        if (_horizontal)
        {
            // the vertical sweep mishandles horizontal edges through pixel centres: set the
            // pixels a span edge lies exactly on
            foreach (long edge in (ReadOnlySpan<long>)[x1, x2])
            {
                if (Frac(edge) == 0)
                {
                    int row = Trunc(edge);
                    if (row >= 0 && row < _rows)
                    {
                        SetPixel(y, row);
                    }
                }
            }

            return;
        }

        long e1 = Ceiling(x1), e2 = Floor(x2);

        // both edges just off pixel centres a pixel apart: one pixel, not two
        if (_dropOutControl != 2 && x2 - x1 - _precision <= _precisionJitter && e1 != x1 && e2 != x2)
        {
            e2 = e1;
        }

        int from = Trunc(e1), to = Trunc(e2);
        if (to >= 0 && from < _width)
        {
            from = Math.Max(from, 0);
            to = Math.Min(to, _width - 1);
            for (int x = from; x <= to; x++)
            {
                SetPixel(x, y);
            }
        }
    }

    /// <summary>Vertical_Sweep_Drop and Horizontal_Sweep_Drop: the pixel a sub-pixel stroke gets.</summary>
    private void SweepDrop(int y, long x1, long x2, Profile left, Profile right)
    {
        long e1 = Ceiling(x1), e2 = Floor(x2), pxl = e1;
        int limit = _horizontal ? _rows : _width;
        if (e1 > e2)
        {
            int dropOutControl = left.Flags & 7;
            if (e1 != e2 + _precision)
            {
                return;
            }

            switch (dropOutControl)
            {
                case 0:
                    pxl = e2;
                    break;
                case 4:
                    pxl = Smart(x1, x2);
                    break;
                case 1:
                case 5:
                    // a stub (the end of a stroke) is left alone unless it overshoots by half a pixel
                    if (left.Next == right && left.Height <= 0
                        && !((left.Flags & OvershootTop) != 0 && x2 - x1 >= _precisionHalf))
                    {
                        return;
                    }

                    if (right.Next == left && left.Start == y
                        && !((left.Flags & OvershootBottom) != 0 && x2 - x1 >= _precisionHalf))
                    {
                        return;
                    }

                    pxl = dropOutControl == 1 ? e2 : Smart(x1, x2);
                    break;
                default:
                    return;
            }

            // a drop-out outside the bitmap takes the pixel inside instead
            if (pxl < 0)
            {
                pxl = e1;
            }
            else if (Trunc(pxl) >= limit)
            {
                pxl = e2;
            }

            // nothing to do if the other pixel is already set
            int other = Trunc(pxl == e1 ? e2 : e1);
            if (other >= 0 && other < limit && (_horizontal ? GetPixel(y, other) : GetPixel(other, y)))
            {
                return;
            }
        }

        int at = Trunc(pxl);
        if (at >= 0 && at < limit)
        {
            if (_horizontal)
            {
                SetPixel(y, at);
            }
            else
            {
                SetPixel(at, y);
            }
        }
    }

    private long Smart(long p, long q) => Floor((p + q + _precision * 63 / 64) >> 1);

    /// <summary>A profile: its flags, first scanline, scanline count and where its x values are.</summary>
    private sealed class Profile
    {
        public int Flags;
        public long Start;
        public int Height;
        public int Offset;
        public Profile? Next;
        public long X;
        public int CountL;
    }
}
