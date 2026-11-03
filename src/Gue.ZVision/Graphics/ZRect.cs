namespace Gue.ZVision.Graphics;

/// <summary>
/// ScummVM's <c>Common::Rect</c>, whose rules the renderer's arithmetic depends on: right and
/// bottom are exclusive, a rectangle is empty when it has no area, and clipping pins each edge
/// inside the other rectangle rather than leaving an inverted one.
/// </summary>
internal readonly record struct ZRect(int Left, int Top, int Right, int Bottom)
{
    public static ZRect Empty => default;

    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public bool IsEmpty => Left >= Right || Top >= Bottom;

    public bool IsValidRect => Left <= Right && Top <= Bottom;

    /// <summary>Rect(w, h): at the origin.</summary>
    public static ZRect FromSize(int width, int height) => new(0, 0, width, height);

    /// <summary>Rect(Point, w, h).</summary>
    public static ZRect At(int x, int y, int width, int height) => new(x, y, x + width, y + height);

    public bool Contains(int x, int y) => Left <= x && x < Right && Top <= y && y < Bottom;

    public bool Intersects(ZRect r) => Left < r.Right && r.Left < Right && Top < r.Bottom && r.Top < Bottom;

    public ZRect FindIntersectingRect(ZRect r)
        => Intersects(r) ? new ZRect(Math.Max(r.Left, Left), Math.Max(r.Top, Top), Math.Min(r.Right, Right), Math.Min(r.Bottom, Bottom)) : Empty;

    public ZRect Extend(ZRect r) => new(Math.Min(Left, r.Left), Math.Min(Top, r.Top), Math.Max(Right, r.Right), Math.Max(Bottom, r.Bottom));

    /// <summary>clip(r): each edge pinned inside <paramref name="r"/>.</summary>
    public ZRect Clip(ZRect r)
    {
        int top = Top < r.Top ? r.Top : Top > r.Bottom ? r.Bottom : Top;
        int left = Left < r.Left ? r.Left : Left > r.Right ? r.Right : Left;
        int bottom = Bottom > r.Bottom ? r.Bottom : Bottom < r.Top ? r.Top : Bottom;
        int right = Right > r.Right ? r.Right : Right < r.Left ? r.Left : Right;
        return new ZRect(left, top, right, bottom);
    }

    public ZRect Clip(int maxWidth, int maxHeight) => Clip(FromSize(maxWidth, maxHeight));

    public ZRect Translate(int dx, int dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);

    public ZRect MoveTo(int x, int y) => new(x, y, Right + x - Left, Bottom + y - Top);

    public ZRect WithWidth(int width) => this with { Right = Left + width };

    public ZRect WithHeight(int height) => this with { Bottom = Top + height };

    public override string ToString() => $"{Left},{Top},{Right},{Bottom}";
}
