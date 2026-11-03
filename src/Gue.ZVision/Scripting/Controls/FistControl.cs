using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Video;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// Fingers raised and lowered, port of ScummVM's <c>FistControl</c> (<c>fist_control.cpp</c>):
/// only Nemesis's two hands in td9e. Each finger has hotspots for when it is up and when it is
/// down; clicking one flips its bit in the key, and the desc file's entry for the change gives
/// the frames to play and the sound to set.
/// </summary>
internal sealed class FistControl : Control
{
    private readonly int _cursor = CursorIndex.Idle;
    private readonly int _soundKey;
    private readonly int _animationId;
    private uint _fiststatus;
    private int _fistnum;
    private int _order;
    private List<ZRect>[] _fistsUp = [];
    private List<ZRect>[] _fistsDwn = [];
    private Entry[] _entries = [];
    private VideoDecoder? _animation;
    private ZRect _anmRect;

    public FistControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Fist)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "sound_key"))
            {
                _soundKey = CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "cursor"))
            {
                _cursor = CursorManager.GetCursorId(values);
            }
            else if (GameFiles.MatchString(param, "descfile"))
            {
                ReadFistFile(values);
            }
            else if (GameFiles.MatchString(param, "animation_id"))
            {
                _animationId = CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
        }
    }

    public override bool Process(uint deltaTimeInMillis)
    {
        if (IsDisabled || _animation is not { IsPlaying: true })
        {
            return false;
        }

        if (_animation.EndOfVideo)
        {
            _animation.Stop();
            ScriptManager.SetStateValue((uint)_animationId, 2);
            return false;
        }

        // WORKAROUND (ScummVM bug #6784): the fingers are drawn at their size, not scaled to the
        // smaller rectangle given, which matches the original
        if (_animation.NeedsUpdate && _animation.DecodeNextFrame() is { } frameData)
        {
            Engine.RenderManager.BlitSurfaceToBkg(frameData, _anmRect.Left, _anmRect.Top);
        }

        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || MouseIn(backgroundImageSpacePos) < 0)
        {
            return false;
        }

        Engine.CursorManager.ChangeCursor(_cursor);
        return true;
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled)
        {
            return false;
        }

        int fistNumber = MouseIn(backgroundImageSpacePos);
        if (fistNumber >= 0)
        {
            SetVenus();
            uint oldStatus = _fiststatus;
            _fiststatus ^= 1u << fistNumber;
            foreach (var entry in _entries)
            {
                if (entry.BitsStrt == oldStatus && entry.BitsEnd == _fiststatus)
                {
                    if (_animation is not null)
                    {
                        _animation.Stop();
                        _animation.SeekToFrame(entry.AnmStrt);
                        _animation.SetEndFrame(entry.AnmEnd);
                        _animation.Start();
                    }

                    ScriptManager.SetStateValue((uint)_animationId, 1);
                    ScriptManager.SetStateValue((uint)_soundKey, entry.Sound);
                    break;
                }
            }

            ScriptManager.SetStateValue(Key, (int)_fiststatus);
        }

        return false;
    }

    public override void Dispose()
    {
        _animation?.Close();
        base.Dispose();
    }

    private void ReadFistFile(string fileName)
    {
        if (ReadDescFile(fileName) is not { } lines)
        {
            Engine.Log.Warning("zvision.control", $"Desc file {fileName} could could be opened");
            return;
        }

        foreach (var (_, param, values) in lines)
        {
            if (GameFiles.MatchString(param, "animation_id"))
            {
                // not used
            }
            else if (GameFiles.MatchString(param, "animation"))
            {
                _animation?.Close();
                _animation = Engine.LoadAnimation(values);
            }
            else if (GameFiles.MatchString(param, "anim_rect"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _anmRect = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "num_fingers"))
            {
                if (CFormat.Scan(values, "%d") is { Count: 1 } n)
                {
                    _fistnum = n.Int(0);
                    _fistsUp = Resize(_fistsUp, _fistnum);
                    _fistsDwn = Resize(_fistsDwn, _fistnum);
                }
            }
            else if (GameFiles.MatchString(param, "entries"))
            {
                if (CFormat.Scan(values, "%d") is { Count: 1 } n)
                {
                    Array.Resize(ref _entries, Math.Max(n.Int(0), 0));
                }
            }
            else if (GameFiles.MatchString(param, "eval_order_ascending"))
            {
                if (CFormat.Scan(values, "%d") is { Count: 1 } n)
                {
                    _order = n.Int(0);
                }
            }
            else if (GameFiles.MatchString(param, "up_hs_num_*"))
            {
                SetHotspotCount(_fistsUp, CFormat.Scan(param, "up_hs_num_%d"), CFormat.Atoi(values));
            }
            else if (GameFiles.MatchString(param, "up_hs_*"))
            {
                SetHotspot(_fistsUp, CFormat.Scan(param, "up_hs_%hd_%hd"), values);
            }
            else if (GameFiles.MatchString(param, "down_hs_num_*"))
            {
                SetHotspotCount(_fistsDwn, CFormat.Scan(param, "down_hs_num_%d"), CFormat.Atoi(values));
            }
            else if (GameFiles.MatchString(param, "down_hs_*"))
            {
                SetHotspot(_fistsDwn, CFormat.Scan(param, "down_hs_%hd_%hd"), values);
            }
            else
            {
                // "entry:from-bits to-bits start end (sound)"
                int entry = CFormat.Atoi(param);
                if (CFormat.Scan(values, "%s %s %d %d (%d)") is { Count: 5 } e && entry >= 0 && entry < _entries.Length)
                {
                    _entries[entry] = new Entry(ReadBits(e.String(0)), ReadBits(e.String(1)), e.Int(2), e.Int(3), e.Int(4));
                }
            }
        }
    }

    private static List<ZRect>[] Resize(List<ZRect>[] fists, int count)
    {
        var resized = new List<ZRect>[Math.Max(count, 0)];
        for (int i = 0; i < resized.Length; i++)
        {
            resized[i] = i < fists.Length ? fists[i] : [];
        }

        return resized;
    }

    private static void SetHotspotCount(List<ZRect>[] fists, ScanResult scan, int num)
    {
        if (scan.Count == 1 && scan.Int(0) >= 0 && scan.Int(0) < fists.Length)
        {
            var boxes = fists[scan.Int(0)];
            if (boxes.Count > num)
            {
                boxes.RemoveRange(num, boxes.Count - num);
            }

            while (boxes.Count < num)
            {
                boxes.Add(ZRect.Empty);
            }
        }
    }

    private static void SetHotspot(List<ZRect>[] fists, ScanResult scan, string values)
    {
        if (scan.Count == 2 && CFormat.Scan(values, "%hd %hd %hd %hd") is { Count: 4 } r)
        {
            int fist = scan.Short(0), box = scan.Short(1);
            if (fist >= 0 && fist < fists.Length && box >= 0 && box < fists[fist].Count)
            {
                fists[fist][box] = new ZRect(r.Short(0), r.Short(1), r.Short(2), r.Short(3));
            }
        }
    }

    /// <summary>readBits: a string of 0s and 1s, the first character the lowest bit.</summary>
    private static uint ReadBits(string str)
    {
        uint bfield = 0;
        for (int i = 0; i < str.Length; i++)
        {
            if (str[i] != '0')
            {
                bfield |= 1u << i;
            }
        }

        return bfield;
    }

    /// <summary>mouseIn: the finger whose hotspots for its present position hold the point, or -1.</summary>
    /// <summary>Which fingers are down, a bit each.</summary>
    internal uint Status => _fiststatus;

    /// <summary>Where the finger can be clicked now, up or down, for tests.</summary>
    internal IReadOnlyList<ZRect> FingerHotspots(int finger) => ((_fiststatus >> finger) & 1) == 1 ? _fistsDwn[finger] : _fistsUp[finger];

    private int MouseIn((int X, int Y) point)
    {
        for (int n = 0; n < _fistnum; n++)
        {
            int i = _order != 0 ? n : _fistnum - 1 - n;
            var boxes = ((_fiststatus >> i) & 1) == 1 ? _fistsDwn[i] : _fistsUp[i];
            if (boxes.Any(b => b.Contains(point.X, point.Y)))
            {
                return i;
            }
        }

        return -1;
    }

    private readonly record struct Entry(uint BitsStrt, uint BitsEnd, int AnmStrt, int AnmEnd, int Sound);
}
