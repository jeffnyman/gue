namespace Gue.ZVision.Common;

/// <summary>
/// LinearScroller (<c>common/scroller.cpp</c>): a value that moves at a steady speed between an
/// idle and an active position, taking <c>period</c> milliseconds for the whole way, and turns
/// back from wherever it is when it is switched. The menus slide with it, and step through their
/// buttons' frames.
/// </summary>
internal sealed class LinearScroller
{
    private readonly short _activePos;
    private readonly short _idlePos;
    private readonly short _deltaPos;
    private readonly short _period;
    private bool _active;

    public LinearScroller(short activePos, short idlePos, short period = 500)
    {
        _activePos = activePos;
        _idlePos = idlePos;
        _deltaPos = (short)(activePos - idlePos);
        _period = period;
        Pos = PrevPos = idlePos;
    }

    public short Pos { get; private set; }

    public short PrevPos { get; private set; }

    public bool IsMoving { get; private set; }

    /// <summary>update: a step towards where it is going; true when it moved, so wants drawing again.</summary>
    public bool Update(uint deltaTime)
    {
        PrevPos = Pos;
        if (_period != 0)
        {
            short targetPos = _active ? _activePos : _idlePos;
            float dPos = 0;
            if (Pos != targetPos)
            {
                dPos = (float)((int)deltaTime * (int)_deltaPos) / _period;
                if ((short)dPos == 0)
                {
                    dPos = _deltaPos > 0 ? 1 : -1;
                }
            }

            if (!_active)
            {
                dPos = -dPos;
            }

            Pos = (short)(Pos + (short)dPos);
            if (dPos == 0 || (dPos > 0 && Pos > targetPos) || (dPos < 0 && Pos < targetPos))
            {
                Pos = targetPos;
            }

            IsMoving = Pos != targetPos;
        }
        else
        {
            Pos = _active ? _activePos : _idlePos;
            IsMoving = false;
        }

        return Pos != PrevPos;
    }

    /// <summary>reset: idle, and there at once.</summary>
    public void Reset()
    {
        SetActive(false);
        Pos = _idlePos;
    }

    public void SetActive(bool active) => _active = active;
}

/// <summary>Scroller: the same in two dimensions.</summary>
internal sealed class Scroller((int X, int Y) activePos, (int X, int Y) idlePos, short period = 500)
{
    private readonly LinearScroller _xScroller = new((short)activePos.X, (short)idlePos.X, period);
    private readonly LinearScroller _yScroller = new((short)activePos.Y, (short)idlePos.Y, period);

    public (int X, int Y) Pos { get; private set; } = idlePos;

    /// <summary>reset: both idle at once; <see cref="Pos"/> follows on the next update, as in ScummVM.</summary>
    public void Reset()
    {
        _xScroller.Reset();
        _yScroller.Reset();
    }

    public void SetActive(bool active)
    {
        _xScroller.SetActive(active);
        _yScroller.SetActive(active);
    }

    public bool IsMoving => _xScroller.IsMoving || _yScroller.IsMoving;

    public bool Update(uint deltaTime)
    {
        bool redraw = _xScroller.Update(deltaTime);
        redraw |= _yScroller.Update(deltaTime);
        Pos = (_xScroller.Pos, _yScroller.Pos);
        return redraw;
    }
}
