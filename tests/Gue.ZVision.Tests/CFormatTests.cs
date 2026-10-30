using Gue.ZVision.Scripting;

namespace Gue.ZVision.Tests;

/// <summary>The sscanf and atoi the script parser relies on, on the shapes the scripts use.</summary>
public class CFormatTests
{
    [Fact]
    public void WhitespaceInTheFormatMatchesAnyRunAndOtherCharactersOnlyThemselves()
    {
        var scan = CFormat.Scan("19397, 0", "%u, %s");
        Assert.Equal(2, scan.Count);
        Assert.Equal(19397u, scan.UInt(0));
        Assert.Equal("0", scan.String(1));

        // the comma must follow the number at once
        Assert.Equal(1, CFormat.Scan("19397 ,0", "%u, %s").Count);

        // and the space may match nothing
        Assert.Equal(2, CFormat.Scan("19397,[20]", "%u, %s").Count);
    }

    [Fact]
    public void CharactersAreTakenAsTheyComeWithoutSkippingSpaces()
    {
        var scan = CFormat.Scan("t, a, 20, 1440", "%c, %c, %c%c, %u");
        Assert.Equal(5, scan.Count);
        Assert.Equal(['t', 'a', '2', '0'], new[] { scan.Char(0), scan.Char(1), scan.Char(2), scan.Char(3) });
        Assert.Equal(1440u, scan.UInt(4));
    }

    [Fact]
    public void WidthsSkippedConversionsAndSizes()
    {
        // the width stops %s, and the next conversion starts on what is left: "rlf" is not a number
        var scan = CFormat.Scan("anim.rlf 0 0 10 -1", "%5s %*u %*u %d %hd");
        Assert.Equal(1, scan.Count);
        Assert.Equal("anim.", scan.String(0));

        // skipped conversions are read but not counted
        scan = CFormat.Scan("anim.rlf 0 0 10 -1", "%24s %*u %*u %d %hd");
        Assert.Equal(3, scan.Count);
        Assert.Equal((short)-1, scan.Short(2));

        scan = CFormat.Scan("3 -2 65537", "%d %hd %hu");
        Assert.Equal((short)-2, scan.Short(1));
        Assert.Equal((ushort)1, scan.UShort(2));
        Assert.IsType<ushort>(scan.Values[2]);

        // %u takes a minus sign and wraps, as strtoul does
        Assert.Equal(uint.MaxValue, CFormat.Scan("-1", "%u").UInt(0));
    }

    [Fact]
    public void FloatsAndTheEndOfInput()
    {
        var scan = CFormat.Scan("angle(30.5)", "angle(%f)");
        Assert.Equal(1, scan.Count);
        Assert.Equal(30.5f, scan.Float(0));
        Assert.Equal(-1, CFormat.Scan("   ", "%d").Count);
        Assert.Equal(0, CFormat.Scan("x", "%d").Count);
    }

    [Theory]
    [InlineData("  42abc", 42)]
    [InlineData("-7", -7)]
    [InlineData("02310", 2310)]
    [InlineData("[19397]", 0)]
    [InlineData("", 0)]
    public void AtoiReadsTheLeadingNumber(string text, int expected) => Assert.Equal(expected, CFormat.Atoi(text));
}
