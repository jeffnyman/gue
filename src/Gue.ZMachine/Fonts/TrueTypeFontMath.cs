namespace Gue.ZMachine.Fonts;

/// <summary>
/// FreeType's fixed-point helpers (<c>fttrigon</c>/<c>ftcalc</c>), whose rounding the metrics
/// depend on: 16.16 scales applied to font units give 26.6 pixel values.
/// </summary>
internal static class TrueTypeFontMath
{
    /// <summary>FT_MulFix: (a * b) / 0x10000, rounded half away from zero.</summary>
    public static int MulFix(long a, long b)
    {
        bool negative = (a < 0) != (b < 0);
        long c = (Math.Abs(a) * Math.Abs(b) + 0x8000) >> 16;
        return (int)(negative ? -c : c);
    }

    /// <summary>FT_DivFix: (a * 0x10000) / b, rounded.</summary>
    public static int DivFix(long a, long b)
    {
        bool negative = (a < 0) != (b < 0);
        a = Math.Abs(a);
        b = Math.Abs(b);
        long q = b == 0 ? 0x7FFFFFFF : ((a << 16) + (b >> 1)) / b;
        return (int)(negative ? -q : q);
    }

    /// <summary>FT_MulDiv: (a * b) / c, rounded.</summary>
    public static int MulDiv(long a, long b, long c)
    {
        bool negative = (a < 0) != (b < 0) != (c < 0);
        a = Math.Abs(a);
        b = Math.Abs(b);
        c = Math.Abs(c);
        long d = c > 0 ? (a * b + (c >> 1)) / c : 0x7FFFFFFF;
        return (int)(negative ? -d : d);
    }

    public static int PixFloor(int x) => x & ~63;

    public static int PixRound(int x) => (x + 32) & ~63;

    public static int PixCeil(int x) => (x + 63) & ~63;

    /// <summary>ScummVM's ftFloor26_6: a C division, so it truncates towards zero.</summary>
    public static int Floor26Dot6(int x) => x / 64;

    /// <summary>ScummVM's ftCeil26_6: (x + 63) / 64 with C division.</summary>
    public static int Ceil26Dot6(int x) => (x + 63) / 64;
}
