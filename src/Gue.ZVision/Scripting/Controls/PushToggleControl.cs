using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// A hotspot that counts up when clicked, port of ScummVM's <c>PushToggleControl</c>
/// (<c>push_toggle_control.cpp</c>): its key goes from 0 to one less than count_to and round
/// again, on the button's release or, with mouse_event(down), its press. Most of both games'
/// controls are these.
/// </summary>
internal sealed class PushToggleControl : Control
{
    private readonly List<ZRect> _hotspots = [];
    private readonly int _cursor = CursorIndex.Active;
    private readonly uint _countTo = 2;
    private readonly bool _onButtonDown;

    public PushToggleControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.PushToggle)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "*_hotspot"))
            {
                if (CFormat.Scan(values, "%u,%u,%u,%u") is { Count: 4 } r)
                {
                    int x = (int)r.UInt(0), y = (int)r.UInt(1);
                    _hotspots.Add(new ZRect(x, y, x + (int)r.UInt(2) + 1, y + (int)r.UInt(3) + 1));
                }
            }
            else if (GameFiles.MatchString(param, "cursor"))
            {
                _cursor = CursorManager.GetCursorId(values);
            }
            else if (GameFiles.MatchString(param, "animation") || GameFiles.MatchString(param, "sound"))
            {
                // not used
            }
            else if (GameFiles.MatchString(param, "count_to"))
            {
                if (CFormat.Scan(values, "%u") is { Count: 1 } count)
                {
                    _countTo = count.UInt(0);
                }
            }
            else if (GameFiles.MatchString(param, "mouse_event"))
            {
                // "double" is not used
                if (values.Equals("up", StringComparison.OrdinalIgnoreCase))
                {
                    _onButtonDown = false;
                }
                else if (values.Equals("down", StringComparison.OrdinalIgnoreCase))
                {
                    _onButtonDown = true;
                }
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
        }

        if (_hotspots.Count == 0)
        {
            engine.Log.Debug("zvision.control", $"Push_toggle {key} was parsed incorrectly");
        }
    }

    public IReadOnlyList<ZRect> Hotspots => _hotspots;

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
        => !_onButtonDown && Toggle(backgroundImageSpacePos);

    public override bool OnMouseDown((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
        => _onButtonDown && Toggle(backgroundImageSpacePos);

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !Contain(backgroundImageSpacePos))
        {
            return false;
        }

        Engine.CursorManager.ChangeCursor(_cursor);
        return true;
    }

    private bool Toggle((int X, int Y) point)
    {
        if (IsDisabled || !Contain(point))
        {
            return false;
        }

        SetVenus();
        int val = ScriptManager.GetStateValue(Key);
        val = (int)((uint)(val + 1) % _countTo);
        ScriptManager.SetStateValue(Key, val);
        return true;
    }

    private bool Contain((int X, int Y) point) => _hotspots.Any(h => h.Contains(point.X, point.Y));
}
