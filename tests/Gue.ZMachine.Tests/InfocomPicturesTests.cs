using System.Security.Cryptography;
using Gue.ZMachine.Blorb;
using Gue.ZMachine.Graphics;

namespace Gue.ZMachine.Tests;

/// <summary>
/// The artwork Infocom's DOS releases carried beside a Version 6 story,
/// in the three graphics standards a PC of the time might have.
/// </summary>
public class InfocomPicturesTests
{
    [Fact]
    public void ADirectoryThatDoesNotFitTheFileIsRefused()
    {
        // [infocom pictures] Sixteen bytes of header claiming a
        // thousand pictures, with nothing behind them.
        var file = new byte[16];
        file[4] = 0xE8;
        file[5] = 0x03;
        file[8] = 12;

        Assert.Throws<InvalidDataException>(() => InfocomPictures.Read(file));
        Assert.Throws<InvalidDataException>(() => InfocomPictures.Read(new byte[8]));
    }

    private const string ReferenceTitle =
        "47175597C5018D5E98E674B698CA694E348ABCF1B48BCECA9634EFCC265FED55";
}
