using Gue.Core.Graphics;

namespace Gue.Made.Graphics;

/// <summary>
/// The visual effects that bring a new screen in, port of ScummVM's <c>ScreenEffects</c>
/// (<c>made/screenfx.cpp</c>): wipes, slides, curtains, a checkerboard and a palette fade, most
/// blending the old palette into the new one as they go. Each step waits 25 ms.
/// </summary>
internal sealed class ScreenEffects(Screen screen)
{
    private static readonly byte[] VfxOffsTable =
    [
        5, 2, 6, 1, 4, 7, 3, 0,
        7, 4, 0, 3, 6, 1, 5, 2,
        2, 5, 1, 6, 3, 0, 4, 7,
        0, 3, 7, 4, 1, 6, 2, 5,
        4, 0, 2, 5, 7, 3, 1, 6,
        1, 6, 4, 0, 2, 5, 7, 3,
        6, 1, 3, 7, 5, 2, 0, 4,
        3, 7, 5, 2, 0, 4, 6, 1,
    ];

    private static readonly byte[] VfxOffsIndexTable = [6, 7, 2, 3, 4, 5, 0, 1];

    private readonly byte[] _fxPalette = new byte[768];
    private int _vfxOffsTable = 6 * 8;
    private int _vfxX1, _vfxY1, _vfxWidth, _vfxHeight;

    private bool _blendActive;
    private byte[] _blendPalette = [];
    private byte[] _blendNewPalette = [];
    private int _blendColorCount;
    private int _blendValue, _blendMaxValue, _blendIncr;

    public async ValueTask RunAsync(int effectNum, Surface8 surface, byte[] palette, byte[] newPalette, int colorCount)
    {
        switch (effectNum)
        {
            case 1: // columns, left to right
                StartBlendedPalette(palette, newPalette, colorCount, 312);
                for (int x = 0; x < 320; x += 8)
                {
                    await Step(() => screen.CopyRectToScreen(surface, x, 0, x, 0, 8, 200));
                }

                break;
            case 2: // columns, right to left
                StartBlendedPalette(palette, newPalette, colorCount, 312);
                for (int x = 312; x >= 0; x -= 8)
                {
                    await Step(() => screen.CopyRectToScreen(surface, x, 0, x, 0, 8, 200));
                }

                break;
            case 3: // rows, top to bottom
                StartBlendedPalette(palette, newPalette, colorCount, 190);
                for (int y = 0; y < 200; y += 10)
                {
                    await Step(() => screen.CopyRectToScreen(surface, 0, y, 0, y, 320, 10));
                }

                break;
            case 4: // rows, bottom to top
                StartBlendedPalette(palette, newPalette, colorCount, 190);
                for (int y = 190; y >= 0; y -= 10)
                {
                    await Step(() => screen.CopyRectToScreen(surface, 0, y, 0, y, 320, 10));
                }

                break;
            case 5: // rows, from the middle out
                StartBlendedPalette(palette, newPalette, colorCount, 90);
                for (int y = 0; y < 100; y += 10)
                {
                    await Step(() =>
                    {
                        screen.CopyRectToScreen(surface, 0, y + 100, 0, y + 100, 320, 10);
                        screen.CopyRectToScreen(surface, 0, 90 - y, 0, 90 - y, 320, 10);
                    });
                }

                break;
            case 6: // curtain open
                StartBlendedPalette(palette, newPalette, colorCount, 152);
                for (int x = 0; x < 160; x += 8)
                {
                    await Step(() => Curtain(surface, x));
                }

                break;
            case 7: // curtain close
                StartBlendedPalette(palette, newPalette, colorCount, 152);
                for (int x = 152; x >= 0; x -= 8)
                {
                    await Step(() => Curtain(surface, x));
                }

                break;
            case 8: // slide in, right to left
                for (int x = 8; x <= 320; x += 8)
                {
                    screen.CopyRectToScreen(surface, 0, 0, 320 - x, 0, x, 200);
                    await screen.UpdateScreenAndWaitAsync(25);
                }

                break;
            case 9: // checkerboard
                for (int i = 0; i < 8; i++)
                {
                    CopyFxRect(surface, 0, 0, 320, 200);
                    // ScummVM sets the step's final palette once; the original stepped through four
                    SetBlendedPalette(palette, newPalette, colorCount, i * 4 + 3, 32);
                    await screen.UpdateScreenAndWaitAsync(25);
                }

                break;
            case 10: // wipe in, left to right
                StartBlendedPalette(palette, newPalette, colorCount, 368);
                for (int x = -56; x < 312; x += 8)
                {
                    await Step(() => CopyFxRect(surface, x, 0, x + 64, 200));
                }

                break;
            case 11: // wipe in, right to left
                StartBlendedPalette(palette, newPalette, colorCount, 368);
                for (int x = 312; x > -56; x -= 8)
                {
                    await Step(() => CopyFxRect(surface, x, 0, x + 64, 200));
                }

                break;
            case 12: // wipe in, top to bottom
                StartBlendedPalette(palette, newPalette, colorCount, 260);
                for (int y = -70; y < 312; y += 10)
                {
                    await Step(() => CopyFxRect(surface, 0, y, 320, y + 80));
                }

                break;
            case 13: // wipe in, bottom to top
                StartBlendedPalette(palette, newPalette, colorCount, 260);
                for (int y = 312; y > -70; y -= 10)
                {
                    await Step(() => CopyFxRect(surface, 0, y, 320, y + 80));
                }

                break;
            case 14: // screen open
            {
                int x = 8, y = 5;
                StartBlendedPalette(palette, newPalette, colorCount, 27);
                for (int i = 0; i < 27; i++)
                {
                    int cx = x, cy = y;
                    await Step(() => CopyFxRect(surface, 160 - cx, 100 - cy, 160 + cx, 100 + cy));
                    x += 8;
                    y += 5;
                }

                break;
            }

            case 15: // open from the middle, sideways
            {
                int x = 8;
                StartBlendedPalette(palette, newPalette, colorCount, 27);
                for (int i = 0; i < 27; i++)
                {
                    int cx = x;
                    await Step(() => CopyFxRect(surface, 160 - cx, 0, 160 + cx, 200));
                    x += 8;
                }

                break;
            }

            case 16: // open from the middle, up and down
            {
                int y = 8;
                StartBlendedPalette(palette, newPalette, colorCount, 27);
                for (int i = 0; i < 27; i++)
                {
                    int cy = y;
                    await Step(() => CopyFxRect(surface, 0, 100 - cy, 320, 100 + cy));
                    y += 5;
                }

                break;
            }

            case 17:
                await FadeOutInAsync(palette, newPalette, colorCount);
                return;
            case 18: // slide in, left to right
                for (int x = 8; x <= 320; x += 8)
                {
                    screen.CopyRectToScreen(surface, 320 - x, 0, 0, 0, x, 200);
                    await screen.UpdateScreenAndWaitAsync(25);
                }

                break;
            case 19: // slide in, top to bottom
                for (int y = 4; y <= 200; y += 4)
                {
                    screen.CopyRectToScreen(surface, 0, 200 - y, 0, 0, 320, y);
                    await screen.UpdateScreenAndWaitAsync(25);
                }

                break;
            case 20: // slide in, bottom to top
                for (int y = 4; y <= 200; y += 4)
                {
                    screen.CopyRectToScreen(surface, 0, 0, 0, 200 - y, 320, y);
                    await screen.UpdateScreenAndWaitAsync(25);
                }

                break;
            default: // 0 and unknown effects: no effect
                SetPalette(palette);
                screen.ShowWorkScreen();
                // ScummVM's workaround for The Manhole, whose animations run too fast without it
                await screen.UpdateScreenAndWaitAsync(100);
                return;
        }

        SetPalette(palette);
    }

    public async ValueTask FlashAsync(int flashCount, byte[] palette, int colorCount)
    {
        if (flashCount < 1)
        {
            flashCount = 1;
        }

        for (int i = 0; i < colorCount * 3; i++)
        {
            _fxPalette[i] = (byte)(255 - palette[i]);
        }

        while (flashCount-- > 0)
        {
            screen.SetRGBPalette(_fxPalette, 0, colorCount);
            await screen.UpdateScreenAndWaitAsync(20);
            screen.SetRGBPalette(palette, 0, colorCount);
            await screen.UpdateScreenAndWaitAsync(20);
        }
    }

    private async ValueTask Step(Action copy)
    {
        copy();
        StepBlendedPalette();
        await screen.UpdateScreenAndWaitAsync(25);
    }

    private void Curtain(Surface8 surface, int x)
    {
        screen.CopyRectToScreen(surface, x + 160, 0, x + 160, 0, 8, 200);
        screen.CopyRectToScreen(surface, 152 - x, 0, 152 - x, 0, 8, 200);
    }

    /// <summary>Fades to black, shows the new screen, and fades up to its palette.</summary>
    private async ValueTask FadeOutInAsync(byte[] palette, byte[] newPalette, int colorCount)
    {
        var tempPalette = new byte[768];
        bool savedPaletteLock = screen.IsPaletteLocked;
        screen.IsPaletteLocked = false;

        palette.CopyTo(tempPalette, 0);

        Array.Clear(palette);
        StartBlendedPalette(palette, newPalette, colorCount, 50);
        for (int i = 0; i < 50; i++)
        {
            StepBlendedPalette();
            await screen.UpdateScreenAndWaitAsync(25);
        }

        screen.SetRGBPalette(palette, 0, colorCount);

        tempPalette.CopyTo(palette, 0);
        screen.ShowWorkScreen();

        Array.Clear(newPalette);
        StartBlendedPalette(palette, newPalette, colorCount, 50);
        for (int i = 0; i < 50; i++)
        {
            StepBlendedPalette();
            await screen.UpdateScreenAndWaitAsync(25);
        }

        screen.SetRGBPalette(palette, 0, colorCount);
        screen.IsPaletteLocked = savedPaletteLock;
    }

    private void SetPalette(byte[] palette)
    {
        if (!screen.IsPaletteLocked)
        {
            screen.SetRGBPalette(palette, 0, 256);
        }
    }

    /// <summary>Mixes from <paramref name="newPalette"/> (value 0) to <paramref name="palette"/> (value max).</summary>
    private void SetBlendedPalette(byte[] palette, byte[] newPalette, int colorCount, int value, int maxValue)
    {
        if (screen.IsPaletteLocked)
        {
            return;
        }

        int mulValue = value * 64 / maxValue;
        for (int i = 0; i < colorCount * 3; i++)
        {
            _fxPalette[i] = (byte)Math.Clamp(newPalette[i] - (newPalette[i] - palette[i]) * mulValue / 64, 0, 255);
        }

        screen.SetRGBPalette(_fxPalette, 0, 256);
    }

    private void StartBlendedPalette(byte[] palette, byte[] newPalette, int colorCount, int maxValue)
    {
        _blendPalette = palette;
        _blendNewPalette = newPalette;
        _blendColorCount = colorCount;
        _blendMaxValue = maxValue;
        _blendIncr = maxValue / 10; // about ten palette updates
        _blendValue = 0;
        // nothing to blend when the palettes are the same
        _blendActive = !palette.AsSpan(0, colorCount * 3).SequenceEqual(newPalette.AsSpan(0, colorCount * 3));
    }

    private void StepBlendedPalette()
    {
        if (!_blendActive || _blendValue > _blendMaxValue)
        {
            return;
        }

        SetBlendedPalette(_blendPalette, _blendNewPalette, _blendColorCount, _blendValue, _blendMaxValue);
        _blendValue = _blendValue == _blendMaxValue ? _blendValue + 1 : Math.Min(_blendValue + _blendIncr, _blendMaxValue);
    }

    /// <summary>
    /// Copies a rectangle to the display in a dither pattern: two pixels of every sixteen per row,
    /// the pattern moving on each call, so eight calls fill it in.
    /// </summary>
    private void CopyFxRect(Surface8 surface, int x1, int y1, int x2, int y2)
    {
        x1 = Math.Clamp(x1, 0, 320);
        y1 = Math.Clamp(y1, 0, 200);
        x2 = Math.Clamp(x2, 0, 320);
        y2 = Math.Clamp(y2, 0, 200);

        x2 -= x1;
        y2 -= y1;
        _vfxX1 = x1 & 0x0E;
        x1 += 16;
        x1 &= 0xFFF0;
        x2 += _vfxX1;
        x2 -= 15;
        if (x2 < 0)
        {
            x2 = 0;
        }

        _vfxWidth = x2 & 0x0E;
        x2 &= 0xFFF0;

        _vfxY1 = y1 & 7;

        var src = surface.Pixels;
        int source = y1 * 320 + x1;
        int addX = x2 / 16;

        while (y2-- > 0)
        {
            int addVal = VfxOffsTable[_vfxOffsTable + _vfxY1] * 2;
            int w;
            _vfxY1 = (_vfxY1 + 1) & 7;

            int pos = source + addVal;
            if (addVal < _vfxX1)
            {
                w = addVal < _vfxWidth ? 1 : 0;
            }
            else
            {
                pos -= 16;
                w = addVal < _vfxWidth ? 2 : 1;
            }

            w += addX;

            while (w-- > 0)
            {
                Copy(pos);
                Copy(pos + 1);
                pos += 16;
            }

            source += 320;
        }

        _vfxHeight = (_vfxHeight + 1) & 7;
        _vfxOffsTable = VfxOffsIndexTable[_vfxHeight] * 8;

        void Copy(int index)
        {
            if ((uint)index < (uint)src.Length)
            {
                screen.SetDisplayPixel(index % 320, index / 320, src[index]);
            }
        }
    }
}
