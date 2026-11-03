using Gue.Core.Hosting;
using Gue.ZVision.Detection;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Graphics;

/// <summary>Where things go on the 640x480 screen: ScummVM's <c>ScreenLayout</c>.</summary>
internal sealed record ScreenLayout(ZRect ScreenArea, ZRect MenuArea, ZRect WorkingArea, ZRect TextArea)
{
    /// <summary>Nemesis: the playfield in the middle, as the released game had it.</summary>
    public static ScreenLayout Nemesis { get; } = new(ZRect.FromSize(640, 480), ZRect.At(64, 0, 512, 32), ZRect.At(64, 80, 512, 320), ZRect.At(64, 420, 512, 60));

    public static ScreenLayout GrandInquisitor { get; } = new(ZRect.FromSize(640, 480), ZRect.At(0, 0, 640, 32), ZRect.At(0, 68, 640, 344), ZRect.At(0, 412, 640, 68));
}

/// <summary>
/// The screen, port of ScummVM's <c>RenderManager</c> (<c>zvision/graphics/render_manager.cpp</c>):
/// the background image and the part of it in view, the panorama and tilt warp, the graphics
/// effects, and the menu and text areas around the working window. Everything is RGB 555 until
/// the screen goes to the host.
/// </summary>
/// <remarks>
/// Left out: the DVD's high-resolution mode and the wide-screen option, which need the MPEG-2
/// movies; the frame limiter and "can render" check, which the engine's loop does.
/// </remarks>
internal sealed class RenderManager
{
    private readonly ZVisionEngine _engine;
    private readonly ScreenLayout _layout;
    private readonly (int X, int Y) _workingAreaCenter;
    private readonly ZRect _menuLetterbox;
    private readonly ZRect _menuOverlay;
    private readonly ZRect _textLetterbox;
    private readonly ZRect _textOverlay;
    private readonly Surface555 _backgroundSurface;
    private readonly Surface555 _effectSurface;
    private readonly Surface555 _warpedSceneSurface;
    private readonly List<GraphicsEffect> _effects = [];
    private Surface555 _currentBackgroundImage = new(0, 0);
    private ZRect _backgroundDirtyRect;
    private ZRect _backgroundSurfaceDirtyRect;
    private ZRect _menuSurfaceDirtyRect;
    private ZRect _textSurfaceDirtyRect;
    private Surface555 _outputSurface;
    private int _backgroundOffset;

    public RenderManager(ZVisionEngine engine, ScreenLayout layout)
    {
        _engine = engine;
        _layout = layout;
        WorkingArea = layout.WorkingArea;
        MenuArea = layout.MenuArea;
        TextArea = layout.TextArea;
        _workingAreaCenter = (WorkingArea.Width / 2, WorkingArea.Height / 2);
        RenderTable = new RenderTable(WorkingArea.Width, WorkingArea.Height);

        _backgroundSurface = new Surface555(WorkingArea.Width, WorkingArea.Height);
        _effectSurface = new Surface555(WorkingArea.Width, WorkingArea.Height);
        _warpedSceneSurface = new Surface555(WorkingArea.Width, WorkingArea.Height);
        _outputSurface = _backgroundSurface;
        MenuSurface = new Surface555(MenuArea.Width, MenuArea.Height);
        TextSurface = new Surface555(TextArea.Width, TextArea.Height);
        Screen = new Surface555(layout.ScreenArea.Width, layout.ScreenArea.Height);

        // initialize: the parts of the menu and text areas outside the working window are black
        // when cleared, the parts over it see-through
        _menuOverlay = MenuArea.FindIntersectingRect(WorkingArea);
        _menuLetterbox = !_menuOverlay.IsEmpty && MenuArea.Left >= WorkingArea.Left && MenuArea.Right <= WorkingArea.Right
            ? new ZRect(MenuArea.Left, MenuArea.Top, MenuArea.Right, WorkingArea.Top)
            : MenuArea;
        _textOverlay = TextArea.FindIntersectingRect(WorkingArea);
        _textLetterbox = !_textOverlay.IsEmpty && TextArea.Left >= WorkingArea.Left && TextArea.Right <= WorkingArea.Right
            ? new ZRect(TextArea.Left, WorkingArea.Bottom, TextArea.Right, TextArea.Bottom)
            : TextArea;
        ClearMenuSurface(force: true);
        ClearTextSurface(force: true);
    }

    /// <summary>The see-through colour of the menu and text surfaces (-1 as a 16-bit pixel).</summary>
    public const ushort TransparentColor = 0xFFFF;

    public RenderTable RenderTable { get; }

    /// <summary>The whole screen as last composed.</summary>
    public Surface555 Screen { get; }

    public ZRect WorkingArea { get; }

    public ZRect MenuArea { get; }

    public ZRect TextArea { get; }

    /// <summary>The menu bar's back buffer, in menu-area coordinates.</summary>
    public Surface555 MenuSurface { get; }

    /// <summary>The subtitle and message back buffer, in text-area coordinates.</summary>
    public Surface555 TextSurface { get; }

    /// <summary>The background image the last set_screen named, for checks.</summary>
    public string? BackgroundImage { get; private set; }

    /// <summary>Images drawn onto the background since it was set, with where they went, for checks.</summary>
    public List<(string FileName, int X, int Y)> PartialImages { get; } = [];

    public int BackgroundWidth => _currentBackgroundImage.Width;

    public int BackgroundHeight => _currentBackgroundImage.Height;

    /// <summary>The background as the scripts have drawn it, before the warp.</summary>
    public Surface555 BackgroundImageSurface => _currentBackgroundImage;

    public IReadOnlyList<GraphicsEffect> Effects => _effects;

    /// <summary>renderSceneToScreen: the effects, the warp, and the menu and text areas, composed onto <see cref="Screen"/>.</summary>
    public void RenderSceneToScreen(bool overlayOnly = false)
    {
        if (!overlayOnly)
        {
            var inputSurface = _backgroundSurface;

            // the effects go onto a copy of the background, or straight onto the background image when ported
            if (_effects.Count > 0)
            {
                bool copied = false;
                var windowRect = ZRect.FromSize(WorkingArea.Width, WorkingArea.Height);
                foreach (var effect in _effects)
                {
                    var rect = effect.Region;
                    var screenSpaceLocation = effect.IsPort ? TransformBackgroundSpaceRectToScreenSpace(rect) : rect;
                    if (windowRect.Intersects(screenSpaceLocation))
                    {
                        if (!copied)
                        {
                            copied = true;
                            _effectSurface.CopyFrom(_backgroundSurface);
                            inputSurface = _effectSurface;
                        }

                        var post = effect.IsPort ? effect.Draw(_currentBackgroundImage.SubArea(rect)) : effect.Draw(_effectSurface.SubArea(rect));
                        BlitSurfaceToSurface(post, ZRect.Empty, _effectSurface, screenSpaceLocation.Left, screenSpaceLocation.Top);
                        screenSpaceLocation = screenSpaceLocation.Clip(windowRect);
                        _backgroundSurfaceDirtyRect = _backgroundSurfaceDirtyRect.IsEmpty ? screenSpaceLocation : _backgroundSurfaceDirtyRect.Extend(screenSpaceLocation);
                    }
                }
            }

            switch (RenderTable.State)
            {
                case RenderState.Panorama:
                case RenderState.Tilt:
                    if (!_backgroundSurfaceDirtyRect.IsEmpty)
                    {
                        RenderTable.MutateImage(_warpedSceneSurface, inputSurface, _engine.ScriptManager.GetStateValue(StateKey.HighQuality) != 0);
                        _outputSurface = _warpedSceneSurface;
                    }

                    break;
                default:
                    _outputSurface = inputSurface;
                    break;
            }

            BlitSurfaceToSurface(_outputSurface, ZRect.Empty, Screen, WorkingArea.Left, WorkingArea.Top);
        }

        TransparentBlit(MenuSurface, Screen, MenuArea.Left, MenuArea.Top);
        TransparentBlit(TextSurface, Screen, TextArea.Left, TextArea.Top);
    }

    /// <summary>renderImageToBackground with no transparency.</summary>
    public void RenderImageToBackground(string fileName, int destX, int destY)
    {
        PartialImages.Add((fileName, destX, destY));
        if (ReadImageToSurface(fileName) is { } surface)
        {
            BlitSurfaceToBkg(surface, destX, destY);
        }
    }

    /// <summary>renderImageToBackground with a transparent colour.</summary>
    public void RenderImageToBackground(string fileName, int destX, int destY, uint colorKey)
    {
        PartialImages.Add((fileName, destX, destY));
        if (ReadImageToSurface(fileName) is { } surface)
        {
            BlitSurfaceToBkg(surface, destX, destY, (int)(colorKey & 0xFFFF));
        }
    }

    /// <summary>renderImageToBackground with the colour of one of the image's pixels transparent.</summary>
    public void RenderImageToBackground(string fileName, int destX, int destY, int keyX, int keyY)
    {
        PartialImages.Add((fileName, destX, destY));
        if (ReadImageToSurface(fileName) is { } surface)
        {
            ushort keyColor = keyX < surface.Width && keyY < surface.Height ? surface[keyX, keyY] : (ushort)0;
            BlitSurfaceToBkg(surface, destX, destY, keyColor);
        }
    }

    /// <summary>readImageToSurface: an image, the right way round for a panorama. Null when the file is missing.</summary>
    public Surface555? ReadImageToSurface(string fileName) => ReadImageToSurface(fileName, RenderTable.State == RenderState.Panorama);

    public Surface555? ReadImageToSurface(string fileName, bool transposed)
    {
        var image = ImageReader.Read(_engine.Files, fileName, transposed);
        if (image is null)
        {
            _engine.Log.Debug("zvision.render", $"Could not open file {fileName}");
        }

        return image;
    }

    /// <summary>loadImage: as <see cref="ReadImageToSurface(string)"/>, with an empty surface for a missing file.</summary>
    public Surface555 LoadImage(string fileName) => ReadImageToSurface(fileName) ?? new Surface555(0, 0);

    public Surface555 LoadImage(string fileName, bool transposed) => ReadImageToSurface(fileName, transposed) ?? new Surface555(0, 0);

    /// <summary>tranposeSurface: rows become columns, as a panorama's images are stored.</summary>
    public static Surface555 TransposeSurface(Surface555 surface)
    {
        var transposed = new Surface555(surface.Height, surface.Width);
        for (int y = 0; y < transposed.Height; y++)
        {
            for (int x = 0; x < transposed.Width; x++)
            {
                transposed[x, y] = surface[y, x];
            }
        }

        return transposed;
    }

    /// <summary>screenSpaceToImageSpace: a screen point as a point in the background image, through the warp and around the panorama.</summary>
    public (int X, int Y) ScreenSpaceToImageSpace(int x, int y)
    {
        if (!WorkingArea.Contains(x, y))
        {
            return (0, 0);
        }

        var point = (X: x - WorkingArea.Left, Y: y - WorkingArea.Top);
        switch (RenderTable.State)
        {
            case RenderState.Panorama:
                point = RenderTable.ConvertWarpedCoordToFlatCoord(point.X, point.Y);
                point.X += _backgroundOffset - _workingAreaCenter.X;
                break;
            case RenderState.Tilt:
                point = RenderTable.ConvertWarpedCoordToFlatCoord(point.X, point.Y);
                point.Y += _backgroundOffset - _workingAreaCenter.Y;
                break;
        }

        if (BackgroundWidth != 0)
        {
            point.X %= BackgroundWidth;
        }

        if (BackgroundHeight != 0)
        {
            point.Y %= BackgroundHeight;
        }

        if (point.X < 0)
        {
            point.X += BackgroundWidth;
        }

        if (point.Y < 0)
        {
            point.Y += BackgroundHeight;
        }

        return point;
    }

    /// <summary>setBackgroundImage: the image the view shows from now on. A missing file leaves the old one.</summary>
    public void SetBackgroundImage(string fileName)
    {
        BackgroundImage = fileName;
        PartialImages.Clear();
        if (ReadImageToSurface(fileName) is { } image)
        {
            _currentBackgroundImage = image;
        }

        _backgroundDirtyRect = ZRect.FromSize(BackgroundWidth, BackgroundHeight);
    }

    /// <summary>setBackgroundPosition: the panorama's x (or tilt's y) at the centre of the view, also the ViewPos state.</summary>
    public void SetBackgroundPosition(int offset)
    {
        if (RenderTable.State is RenderState.Panorama or RenderState.Tilt && _backgroundOffset != offset)
        {
            _backgroundDirtyRect = ZRect.FromSize(BackgroundWidth, BackgroundHeight);
        }

        _backgroundOffset = offset;
        _engine.ScriptManager.SetStateValue(StateKey.ViewPos, offset);
    }

    public int CurrentBackgroundOffset => RenderTable.State is RenderState.Panorama or RenderState.Tilt ? _backgroundOffset : 0;

    /// <summary>blitSurfaceToSurface: a straight copy of part of one surface to a point of another, clipped.</summary>
    public static void BlitSurfaceToSurface(Surface555 src, ZRect srcRect, Surface555 dst, int x, int y)
    {
        if (srcRect.IsEmpty)
        {
            srcRect = ZRect.FromSize(src.Width, src.Height);
        }

        srcRect = srcRect.Clip(src.Width, src.Height);
        var dstRect = ZRect.FromSize(dst.Width, dst.Height).Translate(srcRect.Left - x, srcRect.Top - y);
        srcRect = srcRect.Clip(dstRect);
        if (srcRect.IsEmpty)
        {
            return;
        }

        int dstX = Math.Max(x, 0);
        int dstY = Math.Max(y, 0);
        if (dstX < dst.Width && dstY < dst.Height)
        {
            for (int row = 0; row < srcRect.Height; row++)
            {
                src.Row(srcRect.Top + row).Slice(srcRect.Left, srcRect.Width).CopyTo(dst.Row(dstY + row)[dstX..]);
            }
        }
    }

    /// <summary>blitSurfaceToSurface with a colour key: pixels of that colour are left out.</summary>
    public static void BlitSurfaceToSurface(Surface555 src, ZRect srcRect, Surface555 dst, int x, int y, uint colorKey)
    {
        if (srcRect.IsEmpty)
        {
            srcRect = ZRect.FromSize(src.Width, src.Height);
        }

        srcRect = srcRect.Clip(src.Width, src.Height);
        var dstRect = new ZRect(-x + srcRect.Left, -y + srcRect.Top, -x + srcRect.Left + dst.Width, -y + srcRect.Top + dst.Height);
        srcRect = srcRect.Clip(dstRect);
        if (srcRect.IsEmpty || !srcRect.IsValidRect)
        {
            return;
        }

        ushort key = (ushort)(colorKey & 0xFFFF);
        int dstX = Math.Max(x, 0);
        int dstY = Math.Max(y, 0);
        if (x < dst.Width && y < dst.Height)
        {
            for (int row = 0; row < srcRect.Height; row++)
            {
                var source = src.Row(srcRect.Top + row).Slice(srcRect.Left, srcRect.Width);
                var target = dst.Row(dstY + row)[dstX..];
                for (int i = 0; i < source.Length; i++)
                {
                    if (source[i] != key)
                    {
                        target[i] = source[i];
                    }
                }
            }
        }
    }

    /// <summary>blitSurfaceToBkg: onto the background image, with a colour key when it is 0 or more.</summary>
    public void BlitSurfaceToBkg(Surface555 src, int x, int y, int colorKey = -1)
    {
        if (colorKey >= 0)
        {
            BlitSurfaceToSurface(src, ZRect.Empty, _currentBackgroundImage, x, y, (uint)colorKey);
        }
        else
        {
            BlitSurfaceToSurface(src, ZRect.Empty, _currentBackgroundImage, x, y);
        }

        var dirty = ZRect.FromSize(src.Width, src.Height).Translate(x, y);
        _backgroundDirtyRect = _backgroundDirtyRect.IsEmpty ? dirty : _backgroundDirtyRect.Extend(dirty);
    }

    /// <summary>blitSurfaceToBkgScaled: onto the background image, scaled (nearest) to a rectangle.</summary>
    public void BlitSurfaceToBkgScaled(Surface555 src, ZRect dstRect, int colorKey = -1)
    {
        if (src.Width == dstRect.Width && src.Height == dstRect.Height)
        {
            BlitSurfaceToBkg(src, dstRect.Left, dstRect.Top, colorKey);
            return;
        }

        var scaled = new Surface555(dstRect.Width, dstRect.Height);
        ScaleBuffer(src, scaled);
        BlitSurfaceToBkg(scaled, dstRect.Left, dstRect.Top, colorKey);
    }

    /// <summary>scaleBuffer: nearest neighbour.</summary>
    public static void ScaleBuffer(Surface555 src, Surface555 dst)
    {
        float xscale = (float)src.Width / dst.Width;
        float yscale = (float)src.Height / dst.Height;
        for (int y = 0; y < dst.Height; ++y)
        {
            for (int x = 0; x < dst.Width; ++x)
            {
                dst[x, y] = src[(int)(x * xscale), (int)(y * yscale)];
            }
        }
    }

    /// <summary>ManagedSurface::blitFrom with a different size: nearest neighbour from one rectangle into another.</summary>
    public static void ScaleBlit(Surface555 src, ZRect srcRect, Surface555 dst, ZRect dstRect)
    {
        for (int y = 0; y < dstRect.Height; y++)
        {
            int sy = srcRect.Top + y * srcRect.Height / dstRect.Height;
            for (int x = 0; x < dstRect.Width; x++)
            {
                dst[dstRect.Left + x, dstRect.Top + y] = src[srcRect.Left + x * srcRect.Width / dstRect.Width, sy];
            }
        }
    }

    /// <summary>blitSurfaceToMenu: onto the menu bar, colour 0 see-through by default.</summary>
    public void BlitSurfaceToMenu(Surface555 src, int x, int y, int colorKey = 0)
    {
        BlitSurfaceToSurface(src, ZRect.Empty, MenuSurface, x, y, (uint)colorKey);
        var dirty = ZRect.FromSize(src.Width, src.Height).MoveTo(x, y);
        _menuSurfaceDirtyRect = _menuSurfaceDirtyRect.IsEmpty ? dirty : _menuSurfaceDirtyRect.Extend(dirty);
    }

    /// <summary>clearMenuSurface: what was drawn on the menu bar goes, black outside the window and see-through over it.</summary>
    public void ClearMenuSurface(bool force = false, int colorKey = -1)
    {
        if (force)
        {
            _menuSurfaceDirtyRect = ZRect.FromSize(MenuArea.Width, MenuArea.Height);
        }

        if (!_menuSurfaceDirtyRect.IsEmpty)
        {
            ClearArea(MenuSurface, _menuSurfaceDirtyRect, _menuLetterbox.Translate(-MenuArea.Left, -MenuArea.Top), _menuOverlay.Translate(-MenuArea.Left, -MenuArea.Top), colorKey);
            _menuSurfaceDirtyRect = ZRect.Empty;
        }
    }

    /// <summary>blitSurfaceToText: onto the subtitle area, colour 0 see-through by default.</summary>
    public void BlitSurfaceToText(Surface555 src, int x, int y, int colorKey = 0)
    {
        BlitSurfaceToSurface(src, ZRect.Empty, TextSurface, x, y, (uint)colorKey);
        var dirty = ZRect.FromSize(src.Width, src.Height).MoveTo(x, y);
        _textSurfaceDirtyRect = _textSurfaceDirtyRect.IsEmpty ? dirty : _textSurfaceDirtyRect.Extend(dirty);
    }

    public void ClearTextSurface(bool force = false, int colorKey = -1)
    {
        if (force)
        {
            _textSurfaceDirtyRect = ZRect.FromSize(TextArea.Width, TextArea.Height);
        }

        if (!_textSurfaceDirtyRect.IsEmpty)
        {
            ClearArea(TextSurface, _textSurfaceDirtyRect, _textLetterbox.Translate(-TextArea.Left, -TextArea.Top), _textOverlay.Translate(-TextArea.Left, -TextArea.Top), colorKey);
            _textSurfaceDirtyRect = ZRect.Empty;
        }
    }

    /// <summary>getBkgRect: a copy of part of the background image, or null when the part is outside it.</summary>
    public Surface555? GetBkgRect(ZRect rect)
    {
        var dst = rect.Clip(BackgroundWidth, BackgroundHeight);
        if (dst.IsEmpty || !dst.IsValidRect)
        {
            return null;
        }

        return _currentBackgroundImage.SubArea(dst).Clone();
    }

    /// <summary>
    /// prepareBackground: the part of the background image in view (with the far side of a
    /// panorama when the view straddles its seam) copied into the working-window buffer.
    /// </summary>
    public void PrepareBackground()
    {
        _backgroundDirtyRect = _backgroundDirtyRect.Clip(BackgroundWidth, BackgroundHeight);
        var center = _workingAreaCenter;
        switch (RenderTable.State)
        {
            case RenderState.Panorama:
                {
                    var viewPort = ZRect.FromSize(WorkingArea.Width, WorkingArea.Height).Translate(-(center.X - _backgroundOffset), 0);
                    var drawRect = _backgroundDirtyRect.Clip(viewPort);
                    if (!drawRect.IsEmpty)
                    {
                        BlitSurfaceToSurface(_currentBackgroundImage, drawRect, _backgroundSurface, center.X - _backgroundOffset + drawRect.Left, drawRect.Top);
                    }

                    _backgroundSurfaceDirtyRect = _backgroundDirtyRect.Translate(center.X - _backgroundOffset, 0);

                    // a panorama turns full circle: the image wraps round at its ends
                    if (_backgroundOffset < center.X)
                    {
                        viewPort = viewPort.MoveTo(-(center.X - (_backgroundOffset + BackgroundWidth)), 0);
                        drawRect = _backgroundDirtyRect.Clip(viewPort);
                        if (!drawRect.IsEmpty)
                        {
                            BlitSurfaceToSurface(_currentBackgroundImage, drawRect, _backgroundSurface, center.X - (_backgroundOffset + BackgroundWidth) + drawRect.Left, drawRect.Top);
                        }

                        var wrapped = _backgroundDirtyRect.Translate(center.X - (_backgroundOffset + BackgroundWidth), 0);
                        if (!wrapped.IsEmpty)
                        {
                            _backgroundSurfaceDirtyRect = _backgroundSurfaceDirtyRect.Extend(wrapped);
                        }
                    }
                    else if (BackgroundWidth - _backgroundOffset < center.X)
                    {
                        viewPort = viewPort.MoveTo(-(center.X + BackgroundWidth - _backgroundOffset), 0);
                        drawRect = _backgroundDirtyRect.Clip(viewPort);
                        if (!drawRect.IsEmpty)
                        {
                            BlitSurfaceToSurface(_currentBackgroundImage, drawRect, _backgroundSurface, center.X + BackgroundWidth - _backgroundOffset + drawRect.Left, drawRect.Top);
                        }

                        var wrapped = _backgroundDirtyRect.Translate(center.X + BackgroundWidth - _backgroundOffset, 0);
                        if (!wrapped.IsEmpty)
                        {
                            _backgroundSurfaceDirtyRect = _backgroundSurfaceDirtyRect.Extend(wrapped);
                        }
                    }

                    break;
                }

            case RenderState.Tilt:
                {
                    // a tilt does not wrap
                    var viewPort = ZRect.FromSize(WorkingArea.Width, WorkingArea.Height).Translate(0, -(center.Y - _backgroundOffset));
                    var drawRect = _backgroundDirtyRect.Clip(viewPort);
                    if (!drawRect.IsEmpty)
                    {
                        BlitSurfaceToSurface(_currentBackgroundImage, drawRect, _backgroundSurface, drawRect.Left, center.Y - _backgroundOffset + drawRect.Top);
                    }

                    _backgroundSurfaceDirtyRect = _backgroundDirtyRect.Translate(0, center.Y - _backgroundOffset);
                    break;
                }

            default:
                if (!_backgroundDirtyRect.IsEmpty)
                {
                    BlitSurfaceToSurface(_currentBackgroundImage, _backgroundDirtyRect, _backgroundSurface, _backgroundDirtyRect.Left, _backgroundDirtyRect.Top);
                }

                _backgroundSurfaceDirtyRect = _backgroundDirtyRect;
                break;
        }

        _backgroundDirtyRect = ZRect.Empty;
        _backgroundSurfaceDirtyRect = _backgroundSurfaceDirtyRect.Clip(WorkingArea.Width, WorkingArea.Height);
    }

    public void AddEffect(GraphicsEffect effect) => _effects.Add(effect);

    /// <summary>deleteEffect: every effect with the key (the slot of the region action that made it).</summary>
    public void DeleteEffect(uint key) => _effects.RemoveAll(e => e.Key == key);

    /// <summary>transformBackgroundSpaceRectToScreenSpace: where a rectangle of the background is in the working window, on whichever side of a panorama's seam more of it shows.</summary>
    public ZRect TransformBackgroundSpaceRectToScreenSpace(ZRect src)
    {
        var center = _workingAreaCenter;
        switch (RenderTable.State)
        {
            case RenderState.Panorama:
                if (_backgroundOffset < center.X)
                {
                    var rScreen = ZRect.FromSize(center.X + _backgroundOffset, WorkingArea.Height);
                    var lScreen = ZRect.FromSize(WorkingArea.Width - rScreen.Width, WorkingArea.Height);
                    lScreen = lScreen.Translate(BackgroundWidth - lScreen.Width, 0).Clip(src);
                    rScreen = rScreen.Clip(src);
                    return rScreen.Width < lScreen.Width
                        ? src.Translate(center.X - _backgroundOffset - BackgroundWidth, 0)
                        : src.Translate(center.X - _backgroundOffset, 0);
                }

                if (BackgroundWidth - _backgroundOffset < center.X)
                {
                    var rScreen = ZRect.FromSize(center.X - (BackgroundWidth - _backgroundOffset), WorkingArea.Height);
                    var lScreen = ZRect.FromSize(WorkingArea.Width - rScreen.Width, WorkingArea.Height);
                    lScreen = lScreen.Translate(BackgroundWidth - lScreen.Width, 0).Clip(src);
                    rScreen = rScreen.Clip(src);
                    return lScreen.Width < rScreen.Width
                        ? src.Translate(center.X + (BackgroundWidth - _backgroundOffset), 0)
                        : src.Translate(center.X - _backgroundOffset, 0);
                }

                return src.Translate(center.X - _backgroundOffset, 0);
            case RenderState.Tilt:
                return src.Translate(0, center.Y - _backgroundOffset);
            default:
                return src;
        }
    }

    /// <summary>
    /// makeEffectMap: which pixels of a region of the background are near enough (within
    /// <paramref name="depth"/> steps of each component) to the colour at <paramref name="x"/>,
    /// <paramref name="y"/>, as runs; and how far the light effect may go each way. Null when
    /// the point or region is outside the background.
    /// </summary>
    public List<EffectMapUnit>? MakeEffectMap(int x, int y, int depth, ZRect rect, out int minD, out int maxD)
    {
        minD = 0;
        maxD = 0;
        var bkgRect = ZRect.FromSize(BackgroundWidth, BackgroundHeight);
        if (!bkgRect.Contains(x, y) || !bkgRect.Intersects(rect))
        {
            return null;
        }

        ushort color = _currentBackgroundImage[x, y];
        var (stC1, stC2, stC3) = Surface555.ToRgb(color);
        var map = new List<EffectMapUnit>();
        var unit = new EffectMapUnit(0, false);
        bool first = true;
        int minComp = Math.Min(Math.Min(stC1, stC2), stC3);
        int maxComp = Math.Max(Math.Max(stC1, stC2), stC3);
        int depth8 = (byte)(depth << 3);
        for (int j = 0; j < rect.Height; j++)
        {
            for (int i = 0; i < rect.Width; i++)
            {
                int px = rect.Left + i, py = rect.Top + j;
                ushort curClr = px < BackgroundWidth && py < BackgroundHeight ? _currentBackgroundImage[px, py] : (ushort)0;
                var (cC1, cC2, cC3) = Surface555.ToRgb(curClr);
                bool use = curClr == color
                    || (curClr > color
                        ? cC1 - stC1 < depth8 && cC2 - stC2 < depth8 && cC3 - stC3 < depth8
                        : stC1 - cC1 < depth8 && stC2 - cC2 < depth8 && stC3 - cC3 < depth8);
                if (first)
                {
                    unit = unit with { InEffect = use };
                    first = false;
                }

                if (use)
                {
                    minComp = Math.Min(minComp, Math.Min(Math.Min(cC1, cC2), cC3));
                    maxComp = Math.Max(maxComp, Math.Max(Math.Max(cC1, cC2), cC3));
                }

                if (unit.InEffect == use)
                {
                    unit = unit with { Count = unit.Count + 1 };
                }
                else
                {
                    map.Add(unit);
                    unit = new EffectMapUnit(1, use);
                }
            }
        }

        map.Add(unit);
        minD = minComp - depth8 < 0 ? -(minComp >> 3) : -depth;
        maxD = maxComp + depth8 > 255 ? (255 - maxComp) >> 3 : depth;
        return map;
    }

    /// <summary>makeEffectMap: the pixels of a mask image that are not the transparent colour, as runs.</summary>
    public static List<EffectMapUnit> MakeEffectMap(Surface555 surface, ushort transparent)
    {
        var map = new List<EffectMapUnit>();
        var unit = new EffectMapUnit(0, false);
        bool first = true;
        for (int j = 0; j < surface.Height; j++)
        {
            for (int i = 0; i < surface.Width; i++)
            {
                bool use = surface[i, j] != transparent;
                if (first)
                {
                    unit = unit with { InEffect = use };
                    first = false;
                }

                if (unit.InEffect == use)
                {
                    unit = unit with { Count = unit.Count + 1 };
                }
                else
                {
                    map.Add(unit);
                    unit = new EffectMapUnit(1, use);
                }
            }
        }

        map.Add(unit);
        return map;
    }

    public void MarkDirty() => _backgroundDirtyRect = ZRect.FromSize(BackgroundWidth, BackgroundHeight);

    /// <summary>
    /// updateRotation: turns the panorama by the mouse's and keyboard's speed (halved, as ScummVM
    /// does when the frame limiter is off), counting full turns past the zero point; or moves a
    /// tilt, within its gap.
    /// </summary>
    public void UpdateRotation(int velocity)
    {
        if (velocity == 0)
        {
            return;
        }

        var scripts = _engine.ScriptManager;
        switch (RenderTable.State)
        {
            case RenderState.Panorama:
                {
                    short startPosition = (short)scripts.GetStateValue(StateKey.ViewPos);
                    short newPosition = (short)(startPosition + (RenderTable.PanoramaReverse ? -velocity : velocity));
                    short zeroPoint = (short)RenderTable.PanoramaZeroPoint;
                    if (startPosition >= zeroPoint && newPosition < zeroPoint)
                    {
                        scripts.SetStateValue(StateKey.Rounds, scripts.GetStateValue(StateKey.Rounds) - 1);
                    }

                    if (startPosition <= zeroPoint && newPosition > zeroPoint)
                    {
                        scripts.SetStateValue(StateKey.Rounds, scripts.GetStateValue(StateKey.Rounds) + 1);
                    }

                    SetBackgroundPosition(WrapPanorama(newPosition));
                    break;
                }

            case RenderState.Tilt:
                SetBackgroundPosition(ClampTilt((short)(scripts.GetStateValue(StateKey.ViewPos) + velocity)));
                break;
        }
    }

    /// <summary>checkBorders: the view position put back inside the panorama or tilt.</summary>
    public void CheckBorders()
    {
        if (RenderTable.State is not (RenderState.Panorama or RenderState.Tilt))
        {
            return;
        }

        short startPosition = (short)_engine.ScriptManager.GetStateValue(StateKey.ViewPos);
        int newPosition = RenderTable.State == RenderState.Panorama ? WrapPanorama(startPosition) : ClampTilt(startPosition);
        if (startPosition != newPosition)
        {
            SetBackgroundPosition(newPosition);
        }
    }

    /// <summary>
    /// rotateTo: turns the panorama to a position in <paramref name="time"/> steps of
    /// 500/<paramref name="time"/> ms each, the game clock stopped, the way that is shorter.
    /// </summary>
    public async ValueTask RotateToAsync(int toPos, int time)
    {
        if (RenderTable.State != RenderState.Panorama)
        {
            return;
        }

        if (time == 0)
        {
            time = 1;
        }

        int maxX = BackgroundWidth;
        int curX = CurrentBackgroundOffset;
        if (curX == toPos)
        {
            return;
        }

        int dx;
        if (curX > toPos)
        {
            dx = curX - toPos > maxX / 2 ? (toPos + (maxX - curX)) / time : -(curX - toPos) / time;
        }
        else
        {
            dx = toPos - curX > maxX / 2 ? -((maxX - toPos) + curX) / time : (toPos - curX) / time;
        }

        _engine.StopClock();
        for (int i = 0; i <= time; i++)
        {
            curX = i == time ? toPos : curX + dx;
            if (curX < 0)
            {
                curX = maxX - curX;
            }
            else if (curX >= maxX)
            {
                curX %= maxX;
            }

            SetBackgroundPosition(curX);
            PrepareBackground();
            RenderSceneToScreen();
            _engine.PresentScreen();
            await _engine.Scheduler.Delay(500 / time);
        }

        _engine.StartClock();
    }

    private int WrapPanorama(short position)
    {
        short width = (short)BackgroundWidth;
        if (width != 0)
        {
            position %= width;
        }

        if (position < 0)
        {
            position += width;
        }

        return position;
    }

    private int ClampTilt(short position)
    {
        short height = (short)BackgroundHeight;
        short gap = (short)RenderTable.TiltGap;
        if (position >= height - gap)
        {
            position = (short)(height - gap);
        }

        if (position <= gap)
        {
            position = gap;
        }

        return position;
    }

    /// <summary>The menu or text area's dirty part cleared: black where it is outside the window, the key colour over it.</summary>
    private static void ClearArea(Surface555 surface, ZRect dirty, ZRect letterbox, ZRect overlay, int colorKey)
    {
        var letterboxDirty = dirty.FindIntersectingRect(letterbox);
        if (!letterboxDirty.IsEmpty)
        {
            surface.FillRect(letterboxDirty, 0);
        }

        var overlayDirty = dirty.FindIntersectingRect(overlay);
        if (!overlayDirty.IsEmpty)
        {
            surface.FillRect(overlayDirty, (ushort)colorKey);
        }
    }

    /// <summary>transBlitFrom with the -1 key: the menu and text surfaces over the screen.</summary>
    private static void TransparentBlit(Surface555 src, Surface555 dst, int x, int y)
    {
        for (int row = 0; row < src.Height && y + row < dst.Height; row++)
        {
            var source = src.Row(row);
            var target = dst.Row(y + row);
            for (int i = 0; i < source.Length && x + i < dst.Width; i++)
            {
                if (source[i] != TransparentColor)
                {
                    target[x + i] = source[i];
                }
            }
        }
    }
}
