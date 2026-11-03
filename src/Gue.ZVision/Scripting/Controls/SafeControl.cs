using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Video;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// A dial turned by clicking round it, port of ScummVM's <c>SafeControl</c>
/// (<c>safe_control.cpp</c>): only Nemesis's safe in ac4g. A click in the ring between the inner
/// and outer radius turns the dial to that number; the animation runs to its frame, and when it
/// gets there the key is set to the number.
/// </summary>
internal sealed class SafeControl : Control
{
    private readonly short _statesCount;
    private readonly VideoDecoder? _animation;
    private readonly (int X, int Y) _center;
    private readonly ZRect _rectangle;
    private readonly int _innerRadiusSqr;
    private readonly int _outerRadiusSqr;
    private readonly short _zeroPointer;
    private readonly short _startPointer;
    private short _curState;
    private short _targetFrame;

    public SafeControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Safe)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "animation"))
            {
                _animation = engine.LoadAnimation(values);
                _animation.Start();
            }
            else if (GameFiles.MatchString(param, "rectangle"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _rectangle = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "num_states"))
            {
                _statesCount = (short)CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "center"))
            {
                if (CFormat.Scan(values, "%d %d") is { Count: 2 } c)
                {
                    _center = (c.Int(0), c.Int(1));
                }
            }
            else if (GameFiles.MatchString(param, "dial_inner_radius"))
            {
                short inner = (short)CFormat.Atoi(values);
                _innerRadiusSqr = inner * inner;
            }
            else if (GameFiles.MatchString(param, "radius"))
            {
                short outer = (short)CFormat.Atoi(values);
                _outerRadiusSqr = outer * outer;
            }
            else if (GameFiles.MatchString(param, "zero_radians_offset"))
            {
                _zeroPointer = (short)CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "pointer_offset"))
            {
                _startPointer = (short)CFormat.Atoi(values);
                _curState = _startPointer;
            }
            else if (GameFiles.MatchString(param, "cursor") || GameFiles.MatchString(param, "mirrored"))
            {
                // not used
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
        }

        _animation?.SeekToFrame(_curState);
    }

    public override bool Process(uint deltaTimeInMillis)
    {
        if (IsDisabled)
        {
            return false;
        }

        if (_animation is not null && _animation.CurFrame != _targetFrame && _animation.NeedsUpdate)
        {
            // past the target frame, one back
            if (_animation.CurFrame > _targetFrame)
            {
                _animation.SeekToFrame(_animation.CurFrame - 1);
            }

            var frameData = _animation.DecodeNextFrame();
            if (_animation.CurFrame == _targetFrame)
            {
                ScriptManager.SetStateValue(Key, _curState);
            }

            if (frameData is not null)
            {
                Engine.RenderManager.BlitSurfaceToBkg(frameData, _rectangle.Left, _rectangle.Top);
            }
        }

        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !InDial(backgroundImageSpacePos))
        {
            return false;
        }

        Engine.CursorManager.ChangeCursor(CursorIndex.Active);
        return true;
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !InDial(backgroundImageSpacePos))
        {
            return false;
        }

        SetVenus();
        short tmp2 = StateAfterClick(backgroundImageSpacePos);
        _animation?.SeekToFrame((_curState + _statesCount - _startPointer) % _statesCount);
        _curState = (short)((_statesCount * 2 + tmp2) % _statesCount);
        _targetFrame = (short)((_curState + _statesCount - _startPointer) % _statesCount);
        return true;
    }

    /// <summary>Where the dial turns to for a click on the ring at the point.</summary>
    internal short StateAfterClick((int X, int Y) backgroundImageSpacePos)
    {
        var tmp = (X: backgroundImageSpacePos.X - _center.X, Y: backgroundImageSpacePos.Y - _center.Y);

        // the arguments in this order, which Coverity questions, are what makes the puzzle work
        double dd = Math.Atan2(tmp.X, tmp.Y) * 57.29578;
        short dpState = (short)(360 / _statesCount);
        short mState = (short)((_statesCount - ((((short)dd + 540) % 360) / dpState)) % _statesCount);
        return (short)((mState + _curState - _zeroPointer + _statesCount - 1) % _statesCount);
    }

    /// <summary>The ring's middle, in the background image.</summary>
    internal (int X, int Y) Center => _center;

    private bool InDial((int X, int Y) point)
    {
        if (!_rectangle.Contains(point.X, point.Y))
        {
            return false;
        }

        int dx = point.X - _center.X, dy = point.Y - _center.Y;
        int mR = dx * dx + dy * dy;
        return mR <= _outerRadiusSqr && mR >= _innerRadiusSqr;
    }
}
