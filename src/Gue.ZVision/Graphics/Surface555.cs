namespace Gue.ZVision.Graphics;

/// <summary>
/// A 16-bit surface in the games' RGB 555 (red in bits 10 to 14, green 5 to 9, blue 0 to 4): the
/// <c>Graphics::Surface</c> in ScummVM's resource format. A sub-area is a view onto the same
/// pixels, as <c>getSubArea</c> gives, which is how the graphics effects draw into part of the
/// view.
/// </summary>
internal sealed class Surface555
{
    public Surface555(int width, int height)
        : this(new ushort[Math.Max(width, 0) * Math.Max(height, 0)], 0, width, width, height)
    {
    }

    private Surface555(ushort[] data, int offset, int pitch, int width, int height)
    {
        Data = data;
        Offset = offset;
        Pitch = pitch;
        Width = width;
        Height = height;
    }

    /// <summary>The pixels, shared with any sub-area.</summary>
    public ushort[] Data { get; }

    /// <summary>Where the top-left pixel is in <see cref="Data"/>.</summary>
    public int Offset { get; }

    /// <summary>Pixels from one row to the next.</summary>
    public int Pitch { get; }

    public int Width { get; }

    public int Height { get; }

    public ushort this[int x, int y]
    {
        get => Data[Offset + y * Pitch + x];
        set => Data[Offset + y * Pitch + x] = value;
    }

    public Span<ushort> Row(int y) => Data.AsSpan(Offset + y * Pitch, Width);

    /// <summary>getSubArea: a view of part of the surface, clipped to it.</summary>
    public Surface555 SubArea(ZRect rect)
    {
        rect = rect.Clip(Width, Height);
        return new Surface555(Data, Offset + rect.Top * Pitch + rect.Left, Pitch, rect.Width, rect.Height);
    }

    /// <summary>copyFrom: a copy of the pixels at the other's size; same-sized surfaces copy in place.</summary>
    public void CopyFrom(Surface555 source)
    {
        int width = Math.Min(Width, source.Width);
        int height = Math.Min(Height, source.Height);
        for (int y = 0; y < height; y++)
        {
            source.Row(y)[..width].CopyTo(Row(y));
        }
    }

    public Surface555 Clone()
    {
        var copy = new Surface555(Width, Height);
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>fillRect: clipped to the surface.</summary>
    public void FillRect(ZRect rect, ushort color)
    {
        rect = rect.Clip(Width, Height);
        if (rect.IsEmpty)
        {
            return;
        }

        for (int y = rect.Top; y < rect.Bottom; y++)
        {
            Row(y)[rect.Left..rect.Right].Fill(color);
        }
    }

    public void Fill(ushort color) => FillRect(ZRect.FromSize(Width, Height), color);

    /// <summary>One pixel as 8-bit red, green and blue, as the format's colorToRGB gives them.</summary>
    public static (byte R, byte G, byte B) ToRgb(ushort color)
    {
        int r = (color >> 10) & 0x1F, g = (color >> 5) & 0x1F, b = color & 0x1F;
        return ((byte)((r << 3) | (r >> 2)), (byte)((g << 3) | (g >> 2)), (byte)((b << 3) | (b >> 2)));
    }

    /// <summary>RGBToColor: 8-bit components cut to five bits each.</summary>
    public static ushort FromRgb(int r, int g, int b) => (ushort)(((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3));

    /// <summary>The pixel as 0x00RRGGBB, for a true-colour display.</summary>
    public static uint ToXrgb(ushort color)
    {
        var (r, g, b) = ToRgb(color);
        return (uint)((r << 16) | (g << 8) | b);
    }
}
