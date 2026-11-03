using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// A place to put an item, port of ScummVM's <c>SlotControl</c> (<c>slot_control.cpp</c>): its
/// key is the item in it. Clicking with an eligible item puts it there (taking back any item that
/// was), clicking with none takes the item back; the item's picture is drawn in the rectangle.
/// </summary>
internal sealed class SlotControl : Control
{
    private readonly ZRect _rectangle;
    private readonly ZRect _hotspot;
    private readonly int _cursor = CursorIndex.Active;
    private readonly char _distanceId = '0';
    private readonly List<int> _eligibleObjects = [];
    private int _renderedItem;
    private Surface555? _bkg;

    public SlotControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Slot)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "hotspot"))
            {
                // the third and fourth numbers are the right and bottom, whatever the scripts call them
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _hotspot = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "rectangle"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _rectangle = new ZRect(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "cursor"))
            {
                _cursor = CursorManager.GetCursorId(values);
            }
            else if (GameFiles.MatchString(param, "distance_id"))
            {
                if (CFormat.Scan(values, "%c") is { Count: 1 } c)
                {
                    _distanceId = c.Char(0);
                }
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "eligible_objects"))
            {
                _eligibleObjects.AddRange(ParseEligibleObjects(values));
            }
        }

        if (_hotspot.IsEmpty || _rectangle.IsEmpty)
        {
            engine.Log.Debug("zvision.control", $"Slot {key} was parsed incorrectly");
        }
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !_hotspot.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y))
        {
            return false;
        }

        SetVenus();
        int item = ScriptManager.GetStateValue(Key);
        int mouseItem = ScriptManager.GetStateValue(StateKey.InventoryItem);
        if (item != 0)
        {
            if (mouseItem != 0)
            {
                if (Eligible(mouseItem))
                {
                    ScriptManager.InventoryDrop((short)mouseItem);
                    ScriptManager.InventoryAdd((short)item);
                    ScriptManager.SetStateValue(Key, mouseItem);
                }
            }
            else
            {
                ScriptManager.InventoryAdd((short)item);
                ScriptManager.SetStateValue(Key, 0);
            }
        }
        else if (mouseItem == 0)
        {
            if (Eligible(0))
            {
                ScriptManager.InventoryDrop(0);
                ScriptManager.SetStateValue(Key, 0);
            }
        }
        else if (Eligible(mouseItem))
        {
            ScriptManager.SetStateValue(Key, mouseItem);
            ScriptManager.InventoryDrop((short)mouseItem);
        }

        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !_hotspot.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y))
        {
            return false;
        }

        Engine.CursorManager.ChangeCursor(_cursor);
        return true;
    }

    public override bool Process(uint deltaTimeInMillis)
    {
        if (IsDisabled || !Engine.CanRender)
        {
            return false;
        }

        int curItem = ScriptManager.GetStateValue(Key);
        if (curItem == _renderedItem)
        {
            return false;
        }

        var renderManager = Engine.RenderManager;
        if (_renderedItem != 0 && curItem == 0)
        {
            // the item taken out: the background put back
            if (_bkg is not null)
            {
                renderManager.BlitSurfaceToBkg(_bkg, _rectangle.Left, _rectangle.Top);
            }

            _renderedItem = curItem;
            return false;
        }

        if (_renderedItem == 0)
        {
            _bkg = renderManager.GetBkgRect(_rectangle);
        }
        else if (_bkg is not null)
        {
            renderManager.BlitSurfaceToBkg(_bkg, _rectangle.Left, _rectangle.Top);
        }

        string fileName = Engine.GameId == ZVisionGameId.Nemesis
            ? $"{curItem}{_distanceId}obj.tga"
            : $"g0z{_distanceId}u{curItem:x2}1.tga";
        var srf = renderManager.LoadImage(fileName);

        // centred in the rectangle when smaller
        int drawx = _rectangle.Left;
        int drawy = _rectangle.Top;
        if (_rectangle.Width > srf.Width)
        {
            drawx = _rectangle.Left + (_rectangle.Width - srf.Width) / 2;
        }

        if (_rectangle.Height > srf.Height)
        {
            drawy = _rectangle.Top + (_rectangle.Height - srf.Height) / 2;
        }

        renderManager.BlitSurfaceToBkg(srf, (short)drawx, (short)drawy, 0);
        _renderedItem = curItem;
        return false;
    }

    private bool Eligible(int itemId) => _eligibleObjects.Contains(itemId);
}
