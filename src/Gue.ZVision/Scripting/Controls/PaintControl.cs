using Gue.Core.Hosting;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Scripting.Controls;

/// <summary>
/// Painting with an item, port of ScummVM's <c>PaintControl</c> (<c>paint_control.cpp</c>): only
/// Nemesis's painting puzzle in Lucien's room in Irondune (ch4g). Dragging with an eligible item
/// uncovers the paint image through the brush's shape.
/// </summary>
internal sealed class PaintControl : Control
{
    private const ushort Magenta = 0x7C1F;

    private readonly ZRect _rectangle;
    private readonly int _cursor = CursorIndex.Active;
    private readonly List<int> _eligibleObjects = [];
    private readonly Surface555? _paint;
    private readonly Surface555? _bkg;
    private readonly Surface555? _brush;
    private readonly ushort _colorKey;
    private bool _mouseDown;

    public PaintControl(ZVisionEngine engine, uint key, ScriptReader stream)
        : base(engine, key, ControlType.Paint)
    {
        foreach (var (_, param, values) in ReadBlock(stream))
        {
            if (GameFiles.MatchString(param, "rectangle"))
            {
                if (CFormat.Scan(values, "%d %d %d %d") is { Count: 4 } r)
                {
                    _rectangle = ZRect.At(r.Int(0), r.Int(1), r.Int(2), r.Int(3));
                }
            }
            else if (GameFiles.MatchString(param, "cursor"))
            {
                _cursor = CursorManager.GetCursorId(values);
            }
            else if (GameFiles.MatchString(param, "brush_file"))
            {
                _brush = engine.RenderManager.LoadImage(values, transposed: false);
            }
            else if (GameFiles.MatchString(param, "venus_id"))
            {
                VenusId = CFormat.Atoi(values);
            }
            else if (GameFiles.MatchString(param, "paint_file"))
            {
                _paint = engine.RenderManager.LoadImage(values, transposed: false);
            }
            else if (GameFiles.MatchString(param, "eligible_objects"))
            {
                _eligibleObjects.AddRange(ParseEligibleObjects(values));
            }
        }

        if (_paint is not null)
        {
            // what has been painted so far, magenta (see-through) at first; the paint cut to the rectangle
            _colorKey = Magenta;
            _bkg = new Surface555(_rectangle.Width, _rectangle.Height);
            _bkg.Fill(_colorKey);
            var tmp = new Surface555(_rectangle.Width, _rectangle.Height);
            RenderManager.BlitSurfaceToSurface(_paint, _rectangle, tmp, 0, 0);
            _paint = tmp;
        }
    }

    public override bool OnMouseUp((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (!IsDisabled)
        {
            _mouseDown = false;
        }

        return false;
    }

    public override bool OnMouseDown((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (!IsDisabled && _rectangle.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y)
            && Eligible(ScriptManager.GetStateValue(StateKey.InventoryItem)))
        {
            SetVenus();
            _mouseDown = true;
        }

        return false;
    }

    public override bool OnMouseMove((int X, int Y) screenSpacePos, (int X, int Y) backgroundImageSpacePos)
    {
        if (IsDisabled || !_rectangle.Contains(backgroundImageSpacePos.X, backgroundImageSpacePos.Y)
            || !Eligible(ScriptManager.GetStateValue(StateKey.InventoryItem)))
        {
            return false;
        }

        Engine.CursorManager.ChangeCursor(_cursor);
        if (_mouseDown)
        {
            var bkgRect = Paint(backgroundImageSpacePos);
            if (!bkgRect.IsEmpty)
            {
                var imgRect = bkgRect.Translate(-_rectangle.Left, -_rectangle.Top);
                Engine.RenderManager.BlitSurfaceToBkg(_bkg!.SubArea(imgRect), bkgRect.Left, bkgRect.Top, _colorKey);
            }
        }

        return true;
    }

    private bool Eligible(int itemId) => _eligibleObjects.Contains(itemId);

    /// <summary>paint: the brush at the point uncovers the paint; the part of the background it touched.</summary>
    private ZRect Paint((int X, int Y) point)
    {
        // ScummVM has no paint without a brush and a paint image either: Nemesis always gives both
        if (_brush is null || _paint is null || _bkg is null)
        {
            return ZRect.Empty;
        }

        var paintRect = ZRect.FromSize(_brush.Width, _brush.Height).MoveTo(point.X, point.Y).Clip(_rectangle);
        if (!paintRect.IsEmpty)
        {
            var brushRect = paintRect.Translate(-point.X, -point.Y);
            var bkgRect = paintRect.Translate(-_rectangle.Left, -_rectangle.Top);
            for (int yy = 0; yy < brushRect.Height; yy++)
            {
                for (int xx = 0; xx < brushRect.Width; xx++)
                {
                    if (_brush[brushRect.Left + xx, brushRect.Top + yy] != 0)
                    {
                        _bkg[bkgRect.Left + xx, bkgRect.Top + yy] = _paint[bkgRect.Left + xx, bkgRect.Top + yy];
                    }
                }
            }
        }

        return paintRect;
    }
}
