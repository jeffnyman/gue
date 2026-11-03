using Gue.Core.Graphics;
using Gue.Made.Resources;

namespace Gue.Made.Graphics;

/// <summary>A clip rectangle and the surface it draws to, ScummVM's <c>ClipInfo</c>.</summary>
internal sealed class ClipInfo(Rect clipRect, Surface8 destSurface)
{
    public Rect ClipRect { get; set; } = clipRect;

    public Surface8 DestSurface { get; set; } = destSurface;
}

/// <summary>A sprite channel: a picture (type 1), an object's text (2) or an animation frame (3).</summary>
internal struct SpriteChannel
{
    public short Type;
    public short State;
    public ushort Index;
    public short X, Y;
    public ushort FontNum;
    public short TextColor, OutlineColor;
    public short FrameNum;
    public short Mask;
}

/// <summary>
/// The MADE screen, port of ScummVM's <c>Screen</c> (<c>made/screen.cpp</c>) for Return to Zork.
/// Pictures are drawn to a background screen; sprite channels are composed over a copy of it in
/// the work screen; a visual effect then brings the work screen to the display. The display and
/// its palette stand in for ScummVM's system screen and go to the host on every update.
/// </summary>
/// <remarks>The screen mask and sprite list of the version 2 games are not ported. Text to speech is not ported.</remarks>
internal sealed class Screen
{
    public const int Width = 320;
    public const int Height = 200;
    private const int ChannelCount = 100;

    private static readonly byte[] DefaultMouseCursor =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 1, 15, 15, 1, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 1, 15, 15, 1, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 1, 15, 15, 1, 0, 0, 0, 0, 0,
        0, 1, 1, 1, 1, 1, 1, 1, 15, 15, 1, 0, 0, 0, 0, 0,
        1, 1, 15, 1, 15, 1, 15, 1, 15, 15, 1, 0, 0, 0, 0, 0,
        1, 15, 15, 1, 15, 1, 15, 1, 15, 15, 1, 0, 0, 0, 0, 0,
        1, 15, 15, 15, 15, 15, 15, 15, 15, 15, 1, 0, 1, 1, 1, 0,
        1, 15, 15, 15, 15, 15, 15, 15, 15, 15, 1, 1, 15, 15, 15, 1,
        1, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 1, 1, 1,
        1, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 1, 1, 0, 0,
        1, 1, 15, 15, 15, 15, 15, 15, 15, 15, 15, 1, 1, 0, 0, 0,
        0, 1, 1, 15, 15, 15, 15, 15, 15, 15, 1, 1, 0, 0, 0, 0,
        0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    ];

    private readonly MadeEngine _vm;
    private readonly ScreenEffects _fx;

    private readonly byte[] _palette = new byte[768];
    private readonly byte[] _newPalette = new byte[768];
    private int _paletteColorCount = 256;
    private int _oldPaletteColorCount = 256;
    private bool _paletteInitialized;
    private bool _needPalette;

    private short _textColor;
    private short _outlineColor;
    private short _dropShadowColor;
    private short _textX, _textY;
    private Rect _textRect = new(0, 0, Width, Height);
    private short _currentFontNum;
    private FontResource? _font;
    private ClipInfo _fontDrawCtx;

    private short _clip, _exclude, _ground = 1;
    private int _visualEffectNum;

    private readonly Surface8 _backgroundScreen = new(Width, Height);
    private readonly Surface8 _workScreen = new(Width, Height);
    private readonly ClipInfo _clipArea;
    private readonly ClipInfo _backgroundScreenDrawCtx;
    private readonly ClipInfo _workScreenDrawCtx;
    private readonly ClipInfo[] _excludeClipArea = new ClipInfo[4];
    private readonly bool[] _excludeClipAreaEnabled = new bool[4];

    private ushort _channelsUsedCount;
    private readonly SpriteChannel[] _channels = new SpriteChannel[ChannelCount];

    // the system screen
    private readonly Surface8 _display = new(Width, Height);
    private readonly Rgb[] _displayPalette = new Rgb[256];
    private readonly Surface8 _presented = new(Width, Height);
    private bool _displayPaletteDirty = true;

    // the cursor manager
    private Surface8 _cursor;
    private int _cursorHotX, _cursorHotY;
    private bool _cursorVisible = true;

    public Screen(MadeEngine vm)
    {
        _vm = vm;
        _backgroundScreenDrawCtx = new ClipInfo(new Rect(0, 0, Width, Height), _backgroundScreen);
        _workScreenDrawCtx = new ClipInfo(new Rect(0, 0, Width, Height), _workScreen);
        _clipArea = new ClipInfo(default, _workScreen);
        _fontDrawCtx = new ClipInfo(new Rect(0, 0, Width, Height), _backgroundScreen);
        for (int i = 0; i < 4; i++)
        {
            _excludeClipArea[i] = new ClipInfo(default, _workScreen);
        }

        _fx = new ScreenEffects(this);
        _cursor = new Surface8(16, 16);
        SetDefaultMouseCursor();
        ClearChannels();
    }

    /// <summary>What the player sees, without the cursor.</summary>
    public Surface8 Display => _display;

    public ReadOnlySpan<Rgb> DisplayPalette => _displayPalette;

    public bool IsPaletteLocked { get; set; }

    public bool IsScreenLocked { get; set; }

    public void ClearScreen()
    {
        _backgroundScreen.Fill(0);
        _workScreen.Fill(0);
        _needPalette = true;
    }

    public void SetVisualEffectNum(int visualEffectNum) => _visualEffectNum = visualEffectNum;

    public void SetClipArea(ushort x1, ushort y1, ushort x2, ushort y2) => _clipArea.ClipRect = Rect.FromBounds(x1, y1, x2, y2);

    public void SetExcludeArea(ushort x1, ushort y1, ushort x2, ushort y2)
    {
        Array.Clear(_excludeClipAreaEnabled);

        if (x1 == 0 && y1 == 0 && x2 == 0 && y2 == 0)
        {
            _excludeClipArea[0].ClipRect = new Rect(0, 0, Width, Height);
            _excludeClipAreaEnabled[0] = true;
            return;
        }

        if (y1 > 0 && y2 > 0)
        {
            _excludeClipArea[0].ClipRect = new Rect(0, 0, Width, y1);
            _excludeClipAreaEnabled[0] = true;
        }

        if (y1 < Height && y2 < Height)
        {
            _excludeClipArea[1].ClipRect = Rect.FromBounds(0, y2, Width, Height);
            _excludeClipAreaEnabled[1] = true;
        }

        if (x1 > 0 && x2 > 0)
        {
            _excludeClipArea[2].ClipRect = Rect.FromBounds(0, y1, x1, y2);
            _excludeClipAreaEnabled[2] = true;
        }

        if (x1 < Width && x2 < Width)
        {
            _excludeClipArea[3].ClipRect = Rect.FromBounds(x2, y1, Width, y2);
            _excludeClipAreaEnabled[3] = true;
        }
    }

    public void SetClip(short clip) => _clip = clip;

    public void SetExclude(short exclude) => _exclude = exclude;

    public void SetGround(short ground) => _ground = ground;

    public void SetTextColor(short color) => _textColor = color;

    public void SetTextRect(Rect textRect)
    {
        _textRect = textRect;
        _textX = (short)textRect.Left;
        _textY = (short)textRect.Top;
    }

    public void SetOutlineColor(short color)
    {
        _outlineColor = color;
        _dropShadowColor = -1;
    }

    public void SetDropShadowColor(short color)
    {
        _outlineColor = -1;
        _dropShadowColor = color;
    }

    public void SetTextXY(short x, short y)
    {
        _textX = x;
        _textY = y;
    }

    public void HomeText()
    {
        _textX = (short)_textRect.Left;
        _textY = (short)_textRect.Top;
    }

    /// <summary>
    /// Copies a surface into a clip rectangle, colour 0 transparent, optionally mirrored. The
    /// mirrored copy reads from the same edge ScummVM does, clipped part included.
    /// </summary>
    public static void DrawSurface(Surface8 source, int x, int y, bool flipX, bool flipY, ClipInfo clipInfo)
    {
        var clip = clipInfo.ClipRect;
        var dest = clipInfo.DestSurface;
        int startX = 0, startY = 0;
        int clipWidth = source.Width;
        int clipHeight = source.Height;

        if (x < clip.Left)
        {
            startX = clip.Left - x;
            clipWidth -= startX;
            x = clip.Left;
        }

        if (y < clip.Top)
        {
            startY = clip.Top - y;
            clipHeight -= startY;
            y = clip.Top;
        }

        if (x + clipWidth > clip.Right)
        {
            clipWidth = clip.Right - x;
        }

        if (y + clipHeight > clip.Bottom)
        {
            clipHeight = clip.Bottom - y;
        }

        int linePtrAdd = flipX ? -1 : 1;
        int sourceAdd = flipX ? source.Width - startX - 1 : startX;
        int sourceRow = flipY ? startY + clipHeight - 1 : startY;
        int sourceRowStep = flipY ? -1 : 1;

        var src = source.Pixels;
        var dst = dest.Pixels;
        for (int yc = 0; yc < clipHeight; yc++, sourceRow += sourceRowStep)
        {
            int linePtr = sourceRow * source.Width + sourceAdd;
            int destPtr = (y + yc) * dest.Width + x;
            for (int xc = 0; xc < clipWidth; xc++, linePtr += linePtrAdd)
            {
                byte pixel = src[linePtr];
                if (pixel != 0)
                {
                    dst[destPtr + xc] = pixel;
                }
            }
        }
    }

    public void SetRGBPalette(ReadOnlySpan<byte> palRGB, int start = 0, int count = 256)
    {
        for (int i = 0; i < count; i++)
        {
            _displayPalette[start + i] = new Rgb(palRGB[i * 3], palRGB[i * 3 + 1], palRGB[i * 3 + 2]);
        }

        _displayPaletteDirty = true;
    }

    public void DeleteChannel(ushort channelIndex)
    {
        if (channelIndex is < 1 or >= ChannelCount)
        {
            return;
        }

        ref var channel = ref _channels[channelIndex - 1];
        channel.Type = 0;
        channel.State = 0;
        channel.Index = 0;
    }

    public short GetChannelType(ushort channelIndex) => channelIndex is < 1 or >= ChannelCount ? (short)-1 : _channels[channelIndex - 1].Type;

    public short GetChannelState(ushort channelIndex) => channelIndex is < 1 or >= ChannelCount ? (short)-1 : _channels[channelIndex - 1].State;

    public void SetChannelState(ushort channelIndex, short state)
    {
        if (channelIndex is < 1 or >= ChannelCount || _channels[channelIndex - 1].Type == 0)
        {
            return;
        }

        _channels[channelIndex - 1].State = state;
    }

    public void ClearChannels()
    {
        for (int i = 0; i < ChannelCount; i++)
        {
            _channels[i].Type = 0;
            _channels[i].Index = 0;
            _channels[i].Mask = 0;
        }

        _channelsUsedCount = 0;
    }

    /// <summary>
    /// Draws the channels whose state has every bit of <paramref name="includeStateMask"/> and
    /// none of <paramref name="excludeStateMask"/>. State bit 0: visible; 1: drawn to the
    /// background; 2: clipped to the clip area; 3: clipped to the exclude areas; 4, 5: mirrored.
    /// </summary>
    private void DrawSpriteChannels(ClipInfo clipInfo, short includeStateMask, short excludeStateMask)
    {
        for (int i = 0; i < 4; i++)
        {
            _excludeClipArea[i].DestSurface = clipInfo.DestSurface;
        }

        _clipArea.DestSurface = clipInfo.DestSurface;

        for (int i = 0; i < _channelsUsedCount; i++)
        {
            var channel = _channels[i];
            if ((channel.State & includeStateMask) != includeStateMask || (channel.State & excludeStateMask) != 0)
            {
                continue;
            }

            bool flipX = (channel.State & 0x10) != 0;
            bool flipY = (channel.State & 0x20) != 0;

            switch (channel.Type)
            {
                case 1:
                    foreach (var target in Targets(channel.State, clipInfo))
                    {
                        DrawFlex(channel.Index, channel.X, channel.Y, flipX, flipY, target);
                    }

                    break;
                case 2:
                    PrintObjectText((short)channel.Index, channel.X, channel.Y, (short)channel.FontNum, channel.TextColor, channel.OutlineColor, clipInfo);
                    break;
                case 3:
                    foreach (var target in Targets(channel.State, clipInfo))
                    {
                        DrawAnimFrame(channel.Index, channel.X, channel.Y, channel.FrameNum, flipX, flipY, target);
                    }

                    break;
            }
        }
    }

    private IEnumerable<ClipInfo> Targets(short state, ClipInfo clipInfo)
    {
        if ((state & 4) != 0)
        {
            yield return _clipArea;
        }
        else if ((state & 8) != 0)
        {
            for (int i = 0; i < 4; i++)
            {
                if (_excludeClipAreaEnabled[i])
                {
                    yield return _excludeClipArea[i];
                }
            }
        }
        else
        {
            yield return clipInfo;
        }
    }

    public async ValueTask UpdateSpritesAsync()
    {
        // dirty rectangles are not used, as in ScummVM
        _backgroundScreen.Pixels.CopyTo(_workScreen.Pixels, 0);

        DrawSpriteChannels(_backgroundScreenDrawCtx, 3, 0);
        DrawSpriteChannels(_workScreenDrawCtx, 1, 2);

        CopyRectToScreen(_workScreen, 0, 0, 0, 0, Width, Height);
        await UpdateScreenAndWaitAsync(10);
    }

    /// <summary>Draws a picture and, the first time after a clear, takes its palette as the next one.</summary>
    public ushort DrawFlex(ushort flexIndex, int x, int y, bool flipX, bool flipY, ClipInfo clipInfo)
    {
        if (flexIndex == 0)
        {
            return 0;
        }

        var flex = _vm.Resources.GetPicture(flexIndex) ?? throw new InvalidOperationException($"Failed to find picture {flexIndex}.");
        DrawSurface(flex.Picture, x, y, flipX, flipY, clipInfo);

        // the palette is set in show()
        if (flex.HasPalette && !IsPaletteLocked && _needPalette)
        {
            _oldPaletteColorCount = _paletteColorCount;
            _paletteColorCount = flex.Palette.Length;
            _palette.AsSpan(0, _oldPaletteColorCount * 3).CopyTo(_newPalette);
            for (int i = 0; i < _paletteColorCount; i++)
            {
                _palette[i * 3] = flex.Palette[i].R;
                _palette[i * 3 + 1] = flex.Palette[i].G;
                _palette[i * 3 + 2] = flex.Palette[i].B;
            }

            _needPalette = false;
        }

        return 0;
    }

    public void DrawAnimFrame(ushort animIndex, int x, int y, short frameNum, bool flipX, bool flipY, ClipInfo clipInfo)
    {
        if (frameNum < 0)
        {
            return;
        }

        var anim = _vm.Resources.GetAnimation(animIndex) ?? throw new InvalidOperationException($"Failed to find animation {animIndex}.");
        DrawSurface(anim.GetFrame(frameNum), x, y, flipX, flipY, clipInfo);
    }

    public ushort DrawPic(ushort index, short x, short y, short flipX, short flipY)
    {
        DrawFlex(index, x, y, flipX != 0, flipY != 0, _backgroundScreenDrawCtx);
        return 0;
    }

    public ushort DrawAnimPic(ushort animIndex, short x, short y, short frameNum, short flipX, short flipY)
    {
        DrawAnimFrame(animIndex, x, y, frameNum, flipX != 0, flipY != 0, _backgroundScreenDrawCtx);
        return 0;
    }

    public ushort DrawSprite(ushort flexIndex, short x, short y) => PlaceSprite((ushort)(_channelsUsedCount + 1), flexIndex, x, y);

    public ushort PlaceSprite(ushort channelIndex, ushort flexIndex, short x, short y)
    {
        if (channelIndex is < 1 or >= ChannelCount)
        {
            return 0;
        }

        channelIndex--;
        ref var channel = ref _channels[channelIndex];

        if (_vm.Resources.GetPicture(flexIndex) is not null)
        {
            short state = 1;
            if (_ground == 0)
            {
                state |= 2;
            }

            if (_clip != 0)
            {
                state |= 4;
            }

            if (_exclude != 0)
            {
                state |= 8;
            }

            channel.State = state;
            channel.Type = 1;
            channel.Index = flexIndex;
            channel.X = x;
            channel.Y = y;

            if (_channelsUsedCount <= channelIndex)
            {
                _channelsUsedCount = (ushort)(channelIndex + 1);
            }
        }
        else
        {
            channel.Type = 0;
            channel.State = 0;
        }

        return (ushort)(channelIndex + 1);
    }

    public ushort PlaceAnim(ushort channelIndex, ushort animIndex, short x, short y, short frameNum)
    {
        if (channelIndex is < 1 or >= ChannelCount)
        {
            return 0;
        }

        channelIndex--;
        ref var channel = ref _channels[channelIndex];

        if (_vm.Resources.GetAnimation(animIndex) is { } anim)
        {
            short state = 1;
            if (anim.Flags == 1 || _ground == 0)
            {
                state |= 2;
            }

            if (_clip != 0)
            {
                state |= 4;
            }

            if (_exclude != 0)
            {
                state |= 8;
            }

            channel.State = state;
            channel.Type = 3;
            channel.Index = animIndex;
            channel.FrameNum = frameNum;
            channel.X = x;
            channel.Y = y;

            if (_channelsUsedCount <= channelIndex)
            {
                _channelsUsedCount = (ushort)(channelIndex + 1);
            }
        }
        else
        {
            channel.Type = 0;
            channel.State = 0;
        }

        return (ushort)(channelIndex + 1);
    }

    public short SetAnimFrame(ushort channelIndex, short frameNum)
    {
        if (channelIndex is < 1 or >= ChannelCount || _channels[channelIndex - 1].Type == 0)
        {
            return 0;
        }

        _channels[channelIndex - 1].FrameNum = frameNum;
        return (short)channelIndex;
    }

    public short GetAnimFrame(ushort channelIndex)
        => channelIndex is < 1 or >= ChannelCount || _channels[channelIndex - 1].Type == 0 ? (short)-1 : _channels[channelIndex - 1].FrameNum;

    public ushort PlaceText(ushort channelIndex, ushort textObjectIndex, short x, short y, ushort fontNum, short textColor, short outlineColor)
    {
        if (channelIndex is < 1 or >= ChannelCount || textObjectIndex == 0 || fontNum == 0)
        {
            return 0;
        }

        channelIndex--;

        string text = _vm.Database.GetObject(textObjectIndex)?.GetString() ?? string.Empty;
        SetFont((short)fontNum);
        int textWidth = _font?.GetTextWidth(text) ?? 0;

        if (outlineColor != -1)
        {
            textWidth += 2;
            x--;
            y--;
        }

        if (textWidth > 0 && outlineColor != -1)
        {
            x++;
            y++;
        }

        short state = 1;
        if (_ground == 0)
        {
            state |= 2;
        }

        ref var channel = ref _channels[channelIndex];
        channel.State = state;
        channel.Type = 2;
        channel.Index = textObjectIndex;
        channel.X = x;
        channel.Y = y;
        channel.TextColor = textColor;
        channel.FontNum = fontNum;
        channel.OutlineColor = outlineColor;

        if (_channelsUsedCount <= channelIndex)
        {
            _channelsUsedCount = (ushort)(channelIndex + 1);
        }

        return (ushort)(channelIndex + 1);
    }

    /// <summary>Composes the work screen and brings it to the display through the current visual effect.</summary>
    public async ValueTask ShowAsync()
    {
        if (IsScreenLocked)
        {
            return;
        }

        DrawSpriteChannels(_backgroundScreenDrawCtx, 3, 0);
        _backgroundScreen.Pixels.CopyTo(_workScreen.Pixels, 0);
        DrawSpriteChannels(_workScreenDrawCtx, 1, 2);

        await _fx.RunAsync(_visualEffectNum, _workScreen, _palette, _newPalette, _paletteColorCount);
        _visualEffectNum = 0;

        if (!_paletteInitialized)
        {
            _palette.AsSpan(0, _paletteColorCount * 3).CopyTo(_newPalette);
            _oldPaletteColorCount = _paletteColorCount;
            _paletteInitialized = true;
        }

        await UpdateScreenAndWaitAsync(10);
    }

    public ValueTask FlashAsync(int flashCount) => _fx.FlashAsync(flashCount, _palette, _paletteColorCount);

    public void SetFont(short fontNum)
    {
        if (fontNum == _currentFontNum)
        {
            return;
        }

        _font = _vm.Resources.GetFont(fontNum);
        _currentFontNum = fontNum;
    }

    private void PrintChar(int c, int x, int y, byte color)
    {
        if (_font is null)
        {
            return;
        }

        var charData = _font.GetChar(c);
        var dest = _fontDrawCtx.DestSurface;
        for (int yc = 0; yc < charData.Length; yc++)
        {
            int p = charData[yc];
            int py = y + yc;
            for (int xc = 0; xc < 8; xc++, p <<= 1)
            {
                // ScummVM writes unclipped; text that would run off the surface is dropped here instead
                int px = x + xc;
                if ((p & 0x80) != 0 && (uint)px < (uint)dest.Width && (uint)py < (uint)dest.Height)
                {
                    dest[px, py] = color;
                }
            }
        }
    }

    /// <summary>Prints at the text position inside the text rectangle, wrapping at spaces and moving the position on.</summary>
    public void PrintText(string text)
    {
        const int TabWidth = 5;

        if (_font is null)
        {
            return;
        }

        int textHeight = _font.Height;
        int linePos = 1;
        short x = _textX;
        short y = _textY;

        for (int textPos = 0; textPos < text.Length; textPos++)
        {
            int c = text[textPos] & 0xFF;
            int charWidth = _font.GetCharWidth(c);

            if (c == 9)
            {
                linePos = (linePos / TabWidth + 1) * TabWidth;
                x = (short)(_textRect.Left + linePos * _font.GetCharWidth(32));
            }
            else if (c == 10)
            {
                linePos = 1;
                x = (short)_textRect.Left;
                y += (short)textHeight;
            }
            else if (c == 13)
            {
                linePos = 1;
                x = (short)_textRect.Left;
            }
            else if (c == 32)
            {
                // the word ahead; the original's signed chars end it at the first byte of 0x80 or more
                int wrapPos = textPos + 1;
                int wrapX = x + charWidth;
                while (wrapPos < text.Length && (sbyte)text[wrapPos] is not 0 and not 32 and >= 28)
                {
                    wrapX += _font.GetCharWidth(text[wrapPos]);
                    wrapPos++;
                }

                if (wrapX >= _textRect.Right)
                {
                    linePos = 1;
                    x = (short)_textRect.Left;
                    y += (short)textHeight;
                    charWidth = 0;
                }
            }

            if (x + charWidth > _textRect.Right)
            {
                linePos = 1;
                x = (short)_textRect.Left;
                y += (short)textHeight;
            }

            if (c >= 28)
            {
                if (_dropShadowColor != -1)
                {
                    PrintChar(c, x + 1, y + 1, (byte)_dropShadowColor);
                }

                if (_outlineColor != -1)
                {
                    var outline = (byte)_outlineColor;
                    PrintChar(c, x, y - 1, outline);
                    PrintChar(c, x, y + 1, outline);
                    PrintChar(c, x - 1, y, outline);
                    PrintChar(c, x + 1, y, outline);
                    PrintChar(c, x - 1, y - 1, outline);
                    PrintChar(c, x - 1, y + 1, outline);
                    PrintChar(c, x + 1, y - 1, outline);
                    PrintChar(c, x + 1, y + 1, outline);
                }

                PrintChar(c, x, y, (byte)_textColor);
                x += (short)charWidth;
                linePos++;
            }
        }

        _textX = x;
        _textY = y;
    }

    private void PrintTextEx(string text, short x, short y, short fontNum, short textColor, short outlineColor, ClipInfo clipInfo)
    {
        if (text.Length == 0 || x < 0 || y < 0)
        {
            return;
        }

        short oldFontNum = _currentFontNum;
        var oldTextRect = _textRect;
        var oldFontDrawCtx = _fontDrawCtx;

        _fontDrawCtx = clipInfo;
        SetFont(fontNum);
        SetTextColor(textColor);
        SetOutlineColor(outlineColor);
        SetTextXY(x, y);
        PrintText(text);
        SetTextRect(oldTextRect);
        SetFont(oldFontNum);
        _fontDrawCtx = oldFontDrawCtx;
    }

    private void PrintObjectText(short objectIndex, short x, short y, short fontNum, short textColor, short outlineColor, ClipInfo clipInfo)
    {
        if (objectIndex == 0)
        {
            return;
        }

        PrintTextEx(_vm.Database.GetObject(objectIndex)?.GetString() ?? string.Empty, x, y, fontNum, textColor, outlineColor, clipInfo);
    }

    public short GetTextWidth(short fontNum, string text)
    {
        SetFont(fontNum);
        return (short)(_font?.GetTextWidth(text) ?? 0);
    }

    // The system screen

    internal void ShowWorkScreen() => CopyRectToScreen(_workScreen, 0, 0, 0, 0, Width, Height);

    /// <summary>Copies a rectangle of <paramref name="source"/> (from sx, sy) to the display at x, y, clipped to the display.</summary>
    internal void CopyRectToScreen(Surface8 source, int sx, int sy, int x, int y, int w, int h)
    {
        for (int row = 0; row < h; row++)
        {
            int dy = y + row, syRow = sy + row;
            if ((uint)dy >= Height || (uint)syRow >= (uint)source.Height)
            {
                continue;
            }

            for (int col = 0; col < w; col++)
            {
                int dx = x + col, sxCol = sx + col;
                if ((uint)dx < Width && (uint)sxCol < (uint)source.Width)
                {
                    _display[dx, dy] = source[sxCol, syRow];
                }
            }
        }
    }

    internal void SetDisplayPixel(int x, int y, byte color) => _display[x, y] = color;

    /// <summary>Sends the display, with the cursor drawn over it, and any palette change to the host.</summary>
    public void UpdateScreen()
    {
        var graphics = _vm.Host.Graphics;
        if (_displayPaletteDirty)
        {
            graphics.SetPalette(_displayPalette);
            _displayPaletteDirty = false;
        }

        _presented.CopyFrom(_display);
        if (_cursorVisible)
        {
            var (mx, my) = _vm.CursorPosition;
            DrawSurface(_cursor, mx - _cursorHotX, my - _cursorHotY, false, false, new ClipInfo(_presented.Bounds, _presented));
        }

        graphics.Present(_presented);
    }

    /// <summary>Updates the screen, then lets <paramref name="delay"/> milliseconds pass, taking in events.</summary>
    public async ValueTask UpdateScreenAndWaitAsync(int delay)
    {
        UpdateScreen();
        await _vm.Scheduler.Delay(delay);
        _vm.HandleEvents();
    }

    // The cursor manager

    public void ShowMouse(bool visible) => _cursorVisible = visible;

    /// <summary>A picture as the cursor, colour 0 transparent.</summary>
    public void ReplaceCursor(Surface8 cursor, int hotX, int hotY)
    {
        _cursor = cursor;
        _cursorHotX = hotX;
        _cursorHotY = hotY;
    }

    public void SetDefaultMouseCursor()
    {
        var cursor = new Surface8(16, 16);
        DefaultMouseCursor.CopyTo(cursor.Pixels, 0);
        ReplaceCursor(cursor, 9, 2);
    }
}
