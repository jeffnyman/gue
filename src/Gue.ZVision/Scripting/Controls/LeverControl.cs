using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Video;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// Something dragged through the frames of an animation, port of ScummVM's
/// <c>LeverControl</c> (<c>lever_control.cpp</c>): Nemesis's levers, knockers, dials and orrery.
/// Its .lev file gives each frame a hotspot and the directions that lead to the next frames; the
/// key is the frame. Let go, it runs back along the frame's return route.
/// </summary>
internal sealed class LeverControl : Control
{
    // milliseconds a frame on the way back
    private const int ReturnFramePeriod = 60;

    private readonly int _cursor = CursorIndex.Active;
    private VideoDecoder? _animation;
    private ZRect _animationCoords;
    private bool _mirrored;
    private int _frameCount;
    private int _startFrame;
    private (int X, int Y) _hotspotDelta;
    private FrameInfo[] _frameInfo = [];

    private int _currentFrame;
    private int _lastRenderedFrame;
    private bool _mouseIsCaptured;
    private bool _isReturning;
    private (int X, int Y) _gripOffset;
    private int _returnRoutesCurrentProgress;
    private int _returnRoutesCurrentFrame;
    private uint _accumulatedTime;

    public LeverControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Lever)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "descfile"))
            {
                if (CFormat.Scan(values, "%24s") is { Count: 1 } name)
                {
                    ParseLevFile(name.String(0));
                }
            }
            else if (GameFiles.MatchString(param, "cursor"))
            {
                if (CFormat.Scan(values, "%24s") is { Count: 1 } name)
                {
                    _cursor = CursorManager.GetCursorId(name.String(0));
                }
            }
        }

        RenderFrame(_currentFrame);
    }

    /// <summary>The frame the lever is at.</summary>
    public int CurrentFrame => _currentFrame;

    /// <summary>A frame's hotspot in the background image, for checks.</summary>
    public ZRect Hotspot(int frame) => _frameInfo[frame].Hotspot;

    /// <summary>The ways a drag from the frame can go, each its frame, direction and length, for tests.</summary>
    internal IEnumerable<(int ToFrame, float DirectionX, float DirectionY, float Distance)> Paths(int frame)
        => _frameInfo[frame].Paths.Select(p => (p.ToFrame, p.DirectionX, p.DirectionY, p.Distance));

    /// <summary>How many frames the lever has.</summary>
    internal int FrameCount => _frameInfo.Length;

    public override bool OnMouseDown((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || _currentFrame >= _frameInfo.Length)
        {
            return false;
        }

        var hotspot = _frameInfo[_currentFrame].Hotspot;
        if (hotspot.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y))
        {
            SetVenus();
            _mouseIsCaptured = true;
            _gripOffset = (backgroundImageSpacePos.X - hotspot.Left, backgroundImageSpacePos.Y - hotspot.Top);
        }

        return false;
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled)
        {
            return false;
        }

        if (_mouseIsCaptured)
        {
            _mouseIsCaptured = false;
            ScriptManager.SetStateValue(Key, _currentFrame);
            _isReturning = true;
            _returnRoutesCurrentProgress = 0;
            _returnRoutesCurrentFrame = _currentFrame;
        }

        _gripOffset = (0, 0);
        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || _currentFrame >= _frameInfo.Length)
        {
            return false;
        }

        bool cursorWasChanged = false;
        if (_mouseIsCaptured)
        {
            // ScummVM's loop to follow the mouse through several frames ends after one: the
            // frame it compares with has just been set to the next
            var hotspot = _frameInfo[_currentFrame].Hotspot;
            var gripOrigin = (X: hotspot.Left + _gripOffset.X, Y: hotspot.Top + _gripOffset.Y);
            int nextFrame = GetNextFrame((backgroundImageSpacePos.X - gripOrigin.X, backgroundImageSpacePos.Y - gripOrigin.Y));
            if (nextFrame != _currentFrame)
            {
                _currentFrame = nextFrame;
                ScriptManager.SetStateValue(Key, _currentFrame);
            }

            if (_lastRenderedFrame != _currentFrame)
            {
                RenderFrame(_currentFrame);
            }

            Engine.CursorManager.ChangeCursor(_cursor);
            cursorWasChanged = true;
        }
        else if (_frameInfo[_currentFrame].Hotspot.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y))
        {
            Engine.CursorManager.ChangeCursor(_cursor);
            cursorWasChanged = true;
        }

        return cursorWasChanged;
    }

    public override bool Process(uint deltaTimeInMillis)
    {
        if (IsDisabled || !_isReturning)
        {
            return false;
        }

        // back along the route a frame at a time, each route entry a frame to reach
        var route = _frameInfo[_currentFrame].ReturnRoute;
        _accumulatedTime += deltaTimeInMillis;
        while (_accumulatedTime >= ReturnFramePeriod)
        {
            _accumulatedTime -= ReturnFramePeriod;
            if (_returnRoutesCurrentProgress < route.Count && _returnRoutesCurrentFrame == route[_returnRoutesCurrentProgress])
            {
                _returnRoutesCurrentProgress++;
            }

            if (_returnRoutesCurrentProgress >= route.Count)
            {
                _isReturning = false;
                _currentFrame = _returnRoutesCurrentFrame;
                return false;
            }

            int toFrame = route[_returnRoutesCurrentProgress];
            if (_returnRoutesCurrentFrame < toFrame)
            {
                _returnRoutesCurrentFrame++;
            }
            else if (_returnRoutesCurrentFrame > toFrame)
            {
                _returnRoutesCurrentFrame--;
            }

            ScriptManager.SetStateValue(Key, _returnRoutesCurrentFrame);
            RenderFrame(_returnRoutesCurrentFrame);
        }

        return false;
    }

    public override void Dispose()
    {
        _animation?.Close();
        base.Dispose();
    }

    private void ParseLevFile(string fileName)
    {
        if (ReadDescFile(fileName) is not { } lines)
        {
            Engine.Log.Warning("zvision.control", $"LEV file {fileName} could could be opened");
            return;
        }

        int id = 0;
        int frameNumber = 0;
        foreach (var (rawLine, param, values) in lines)
        {
            if (GameFiles.MatchString(param, "animation_id"))
            {
                if (CFormat.Scan(values, "%d") is { Count: 1 } scan)
                {
                    id = scan.Int(0);
                }
            }
            else if (GameFiles.MatchString(param, "filename"))
            {
                _animation?.Close();
                _animation = Engine.LoadAnimation(values);
            }
            else if (GameFiles.MatchString(param, "skipcolor"))
            {
                // not used
            }
            else if (GameFiles.MatchString(param, "anim_coords"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _animationCoords = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "mirrored"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } mirrored)
                {
                    _mirrored = mirrored.UInt(0) != 0;
                }
            }
            else if (GameFiles.MatchString(param, "frames"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } frames)
                {
                    _frameCount = (int)frames.UInt(0);
                    _frameInfo = new FrameInfo[_frameCount];
                    for (int i = 0; i < _frameCount; i++)
                    {
                        _frameInfo[i] = new FrameInfo();
                    }
                }
            }
            else if (GameFiles.MatchString(param, "elsewhere") || GameFiles.MatchString(param, "out_of_control"))
            {
                // not used
            }
            else if (GameFiles.MatchString(param, "start_pos"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } start)
                {
                    _startFrame = (int)start.UInt(0);
                    _currentFrame = _startFrame;
                }
            }
            else if (GameFiles.MatchString(param, "hotspot_deltas"))
            {
                if (CFormat.Scan(values, "%u %u") is { Count: 2 } delta)
                {
                    _hotspotDelta = ((int)delta.UInt(0), (int)delta.UInt(1));
                }
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
            else
            {
                // "frame:x y" and the frame's moves and return routes
                string line = rawLine.ToLowerInvariant();
                if (CFormat.Scan(line, "%u:%u %u") is { Count: 3 } at)
                {
                    frameNumber = (int)at.UInt(0);
                    int x = (int)at.UInt(1), y = (int)at.UInt(2);
                    if (frameNumber < _frameInfo.Length)
                    {
                        _frameInfo[frameNumber].Hotspot = new ZRect(x, y, x + _hotspotDelta.X, y + _hotspotDelta.Y);
                    }
                }

                ParseFrameRoutes(line, frameNumber);
            }
        }

        // WORKAROUND for Nemesis's orrery (tz2e): the left lever's animation is out of line with the background
        if (id == 2926)
        {
            _animationCoords = new ZRect(_animationCoords.Left - 1, _animationCoords.Top + 1, _animationCoords.Right + 1, _animationCoords.Bottom - 4);
        }

        // each move's step: how far its frame's hotspot is from the next one's
        for (int frame = 0; frame < _frameCount; frame++)
        {
            foreach (var path in _frameInfo[frame].Paths)
            {
                if (path.ToFrame < _frameInfo.Length)
                {
                    var from = _frameInfo[frame].Hotspot;
                    var to = _frameInfo[path.ToFrame].Hotspot;
                    float dx = to.Left - from.Left, dy = to.Top - from.Top;
                    path.Distance *= MathF.Sqrt(dx * dx + dy * dy);
                }
            }
        }
    }

    /// <summary>"D=to,angle" moves and "P(from to to)" return steps, as Common::StringTokenizer reads them.</summary>
    private void ParseFrameRoutes(string line, int frameNumber)
    {
        var tokenizer = new Tokenizer(line, " ^=()~");
        tokenizer.NextToken();
        tokenizer.NextToken();
        string token = tokenizer.NextToken();
        while (!tokenizer.Empty)
        {
            if (token == "d")
            {
                token = tokenizer.NextToken();
                if (CFormat.Scan(token, "%u,%u") is { Count: 2 } d && frameNumber < _frameInfo.Length)
                {
                    _frameInfo[frameNumber].Paths.Add(new PathSegment(d.UInt(1), (int)d.UInt(0)));
                }
            }
            else if (token.StartsWith('p'))
            {
                // P(<from> to <to>)
                tokenizer.NextToken();
                tokenizer.NextToken();
                token = tokenizer.NextToken();
                if (frameNumber < _frameInfo.Length)
                {
                    _frameInfo[frameNumber].ReturnRoute.Add(CFormat.Atoi(token));
                }
            }

            token = tokenizer.NextToken();
        }
    }

    /// <summary>getNextFrame: the first move from this frame the mouse has gone at least half of.</summary>
    private int GetNextFrame((int X, int Y) deltaPos)
    {
        foreach (var path in _frameInfo[_currentFrame].Paths)
        {
            float dot = deltaPos.X * path.DirectionX + deltaPos.Y * path.DirectionY;
            if (dot >= path.Distance / 2)
            {
                return path.ToFrame;
            }
        }

        return _currentFrame;
    }

    private void RenderFrame(int frameNumber)
    {
        _lastRenderedFrame = frameNumber;

        // ScummVM compares with the frame it has just recorded, so the mirrored half is never used
        if (frameNumber != 0 && frameNumber < _lastRenderedFrame && _mirrored)
        {
            frameNumber = (_frameCount * 2) - frameNumber - 1;
        }

        if (_animation is null)
        {
            return;
        }

        _animation.SeekToFrame(frameNumber);
        if (_animation.DecodeNextFrame() is { } frameData)
        {
            Engine.RenderManager.BlitSurfaceToBkgScaled(frameData, _animationCoords);
        }
    }

    private sealed class PathSegment(uint angle, int toFrame)
    {
        private readonly float _angle = RenderTable.DegreesToRadians(angle);

        public int ToFrame { get; } = toFrame;

        public float DirectionX => MathF.Cos(_angle);

        public float DirectionY => -MathF.Sin(_angle);

        public float Distance { get; set; } = 1.0f;
    }

    private sealed class FrameInfo
    {
        public ZRect Hotspot { get; set; }

        public List<PathSegment> Paths { get; } = [];

        public List<int> ReturnRoute { get; } = [];
    }

    /// <summary>Common::StringTokenizer: tokens between any of the delimiters; empty when none is left.</summary>
    private sealed class Tokenizer(string str, string delimiters)
    {
        private int _tokenEnd;

        public bool Empty
        {
            get
            {
                for (int i = _tokenEnd; i < str.Length; i++)
                {
                    if (!delimiters.Contains(str[i]))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public string NextToken()
        {
            int begin = _tokenEnd;
            while (begin < str.Length && delimiters.Contains(str[begin]))
            {
                begin++;
            }

            _tokenEnd = begin;
            while (_tokenEnd < str.Length && !delimiters.Contains(str[_tokenEnd]))
            {
                _tokenEnd++;
            }

            return str[begin.._tokenEnd];
        }
    }
}
