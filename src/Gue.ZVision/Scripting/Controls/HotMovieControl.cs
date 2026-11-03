using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Video;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// A moving hotspot on a looping animation, port of ScummVM's <c>HotMovControl</c>
/// (<c>hotmov_control.cpp</c>): only Nemesis's vw3j. The .hsm file gives the hotspot in each
/// frame; clicking it while the animation plays sets the key to 1, and the key is 2 once the
/// animation has played its cycles.
/// </summary>
internal sealed class HotMovieControl : Control
{
    private readonly int _framesCount;
    private readonly int _cyclesCount;
    private readonly VideoDecoder? _animation;
    private readonly ZRect _rectangle;
    private ZRect[] _frames = [];
    private int _cycle;

    public HotMovieControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.HotMovie)
    {
        ScriptManager.SetStateValue(Key, 0);
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "hs_frame_list"))
            {
                ReadHsFile(values);
            }
            else if (GameFiles.MatchString(param, "rectangle"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _rectangle = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "num_frames"))
            {
                _framesCount = CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "num_cycles"))
            {
                _cyclesCount = CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "animation"))
            {
                if (CFormat.Scan(values, "%s") is { Count: 1 } name)
                {
                    _animation = engine.LoadAnimation(name.String(0));
                    _animation.Start();
                }
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
        }
    }

    public override bool Process(uint deltaTimeInMillis)
    {
        if (IsDisabled || _cycle >= _cyclesCount)
        {
            return false;
        }

        if (_animation is { EndOfVideo: true })
        {
            _cycle++;
            if (_cycle == _cyclesCount)
            {
                ScriptManager.SetStateValue(Key, 2);
                return false;
            }

            _animation.Rewind();
        }

        if (_animation is { NeedsUpdate: true } && _animation.DecodeNextFrame() is { } frameData)
        {
            Engine.RenderManager.BlitSurfaceToBkgScaled(frameData, _rectangle);
        }

        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !InHotspot(backgroundImageSpacePos))
        {
            return false;
        }

        Engine.CursorManager.ChangeCursor(CursorIndex.Active);
        return true;
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !InHotspot(backgroundImageSpacePos))
        {
            return false;
        }

        SetVenus();
        ScriptManager.SetStateValue(Key, 1);
        return true;
    }

    public override void Dispose()
    {
        _animation?.Close();
        base.Dispose();
    }

    /// <summary>The point is in the hotspot of the frame showing, while the cycles last.</summary>
    /// <summary>The hotspot of the frame on show, or an empty one, for tests.</summary>
    internal ZRect CurrentHotspot => _animation is { CurFrame: >= 0 } a && a.CurFrame < _frames.Length && _cycle < _cyclesCount ? _frames[a.CurFrame] : ZRect.Empty;

    private bool InHotspot((int X, int Y) point)
    {
        if (_animation is null || _cycle >= _cyclesCount)
        {
            return false;
        }

        // ScummVM's mouse-up has no check for before the first frame, which would read outside its list
        int frame = _animation.CurFrame;
        return frame >= 0 && frame < _frames.Length && _frames[frame].Contains(point.X, point.Y);
    }

    private void ReadHsFile(string fileName)
    {
        if (_framesCount == 0)
        {
            return;
        }

        using var file = Engine.Files.OpenFile(fileName);
        if (file is null)
        {
            Engine.Log.Warning("zvision.control", $"HS file {fileName} could could be opened");
            return;
        }

        var data = new byte[file.Length];
        file.ReadExactly(data);
        var reader = new ScriptReader(data);
        _frames = new ZRect[_framesCount];
        while (!reader.Eos)
        {
            if (CFormat.Scan(reader.ReadLine(), "%d:%d %d %d %d~") is { Count: 5 } r)
            {
                int frame = r.Int(0);
                if (frame >= 0 && frame < _framesCount)
                {
                    _frames[frame] = new ZRect(r.Int(1), r.Int(2), r.Int(3), r.Int(4));
                }
            }
        }
    }
}
