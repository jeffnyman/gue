using Gue.ZVision.Files;

namespace Gue.ZVision.Tests;

public class LzssTests
{
    private static byte[] Decompress(int size, params byte[] packed) => LzssReadStream.Decompress(new MemoryStream(packed), size);

    [Fact]
    public void SetFlagBitsAreLiterals()
    {
        Assert.Equal("ABCDEFGH"u8.ToArray(), Decompress(8, [0xFF, .. "ABCDEFGH"u8]));
    }

    [Fact]
    public void TheWindowStartsAsSpacesBeforeItsCursor()
    {
        // a reference to offset 0, three bytes long: the spaces the window starts with
        Assert.Equal("   "u8.ToArray(), Decompress(3, 0x00, 0x00, 0x00));
    }

    [Fact]
    public void AReferenceMayOverlapWhatItWrites()
    {
        // "AB" lands at 0xFEE and 0xFEF; a three-byte copy from 0xFEE reads the 'A' it has just written
        Assert.Equal("ABABA"u8.ToArray(), Decompress(5, 0x03, (byte)'A', (byte)'B', 0xEE, 0xF0));
    }

    [Fact]
    public void LengthsRunFromThreeToEighteen()
    {
        // the low nibble of the second byte is the length less three
        Assert.Equal(new string(' ', 18), System.Text.Encoding.ASCII.GetString(Decompress(18, 0x00, 0x00, 0x0F)));
    }

    [Fact]
    public void ARunPastTheEndIsCutShortAndTheEndOfDataStopsIt()
    {
        var stream = new LzssReadStream(new MemoryStream([0x00, 0x00, 0x0F]));
        var two = new byte[2];
        Assert.Equal(2, stream.Read(two));
        Assert.False(stream.Eos);

        // the data is used up: the next read finds nothing
        Assert.Equal(0, stream.Read(new byte[4]));
        Assert.True(stream.Eos);
    }
}
