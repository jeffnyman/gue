using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Graphics;
using Gue.Made.Resources;

namespace Gue.Made.Tests;

public class ImageDecoderTests
{
    [Fact]
    public void SolidBlocksFillTheirFourByFourSquares()
    {
        // an 8x4 picture: one command word (two blocks, both command 0), then the two block colours
        byte[] source = [0x00, 0x00, 7, 9];
        var surface = new Surface8(8, 4);

        ImageDecoder.DecompressImage(source, surface, cmdOffs: 0, pixelOffs: 2, maskOffs: 4, lineSize: 2, 0, 0, 0);

        for (int y = 0; y < 4; y++)
        {
            Assert.Equal([7, 7, 7, 7, 9, 9, 9, 9], surface.Row(y).ToArray());
        }
    }

    [Fact]
    public void TwoColourBlocksFollowTheirMask()
    {
        // one block, command 1: colours 3 and 5, mask 0x8001 sets the first and last pixel to colour 5
        byte[] source = [0x01, 0x00, 3, 5, 0x01, 0x80];
        var surface = new Surface8(4, 4);

        ImageDecoder.DecompressImage(source, surface, cmdOffs: 0, pixelOffs: 2, maskOffs: 4, lineSize: 2, 0, 0, 0);

        Assert.Equal([5, 3, 3, 3], surface.Row(0).ToArray());
        Assert.Equal([3, 3, 3, 5], surface.Row(3).ToArray());
    }

    [Fact]
    public void DeltaFramesKeepThePixelsTheyDoNotSet()
    {
        byte[] source = [0x00, 0x00, 0];
        var surface = new Surface8(4, 4);
        surface.Fill(6);

        ImageDecoder.DecompressImage(source, surface, cmdOffs: 0, pixelOffs: 2, maskOffs: 3, lineSize: 2, 0, 0, 0, deltaFrame: true);

        Assert.All(surface.Pixels, p => Assert.Equal(6, p));
    }

    [Fact]
    public void RleCopiesLiteralsAndRepeatsRuns()
    {
        // 0x02: copy three bytes; 0xFE: repeat the next byte three times
        Assert.Equal([1, 2, 3, 9, 9, 9], ImageDecoder.RleDecompress([0x02, 1, 2, 3, 0xFE, 9]));
    }
}

/// <summary>Reads Return to Zork's own resource archive. Skipped without the game data.</summary>
public class ResourceTests
{
    private static (IGameContainer Container, string Folder)? Rtz()
    {
        var root = GameLibrary.Folder("return-to-zork");
        if (root is null || new EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root) is not var (container, _))
        {
            return null;
        }

        return (container, container.Path);
    }

    [Fact]
    public void TheArchiveIndexesEveryResourceType()
    {
        if (Rtz() is not var (game, _))
        {
            return;
        }

        using var reader = new ResourceReader(game.Open("rtzcd.prj"));

        Assert.Equal(1797, reader.Count(ResourceType.Flex));
        Assert.Equal(303, reader.Count(ResourceType.Anim));
        Assert.Equal(1438, reader.Count(ResourceType.Snds));
        Assert.Equal(243, reader.Count(ResourceType.Xmid));
        Assert.Equal(100, reader.Count(ResourceType.Font));
        Assert.Equal(100, reader.Count(ResourceType.Menu));
    }

    [Fact]
    public void BackgroundsAreFullScreenWithTheirOwnPalette()
    {
        if (Rtz() is not var (game, _))
        {
            return;
        }

        using var reader = new ResourceReader(game.Open("rtzcd.prj"));
        var picture = reader.GetPicture(1)!;

        Assert.True(picture.HasPalette);
        Assert.Equal(256, picture.Palette.Length);
        Assert.Equal((320, 200), (picture.Picture.Width, picture.Picture.Height));
        Assert.Same(picture, reader.GetPicture(1));
    }

    [Fact]
    public void EveryPictureAnimationFontAndMenuDecodes()
    {
        if (Rtz() is not var (game, _))
        {
            return;
        }

        using var reader = new ResourceReader(game.Open("rtzcd.prj"));
        int decoded = 0;
        for (int i = 1; i < reader.Count(ResourceType.Flex); i++)
        {
            decoded += reader.GetPicture(i) is null ? 0 : 1;
        }

        for (int i = 1; i < reader.Count(ResourceType.Anim); i++)
        {
            decoded += reader.GetAnimation(i) is { Count: > 0 } ? 1 : 0;
        }

        for (int i = 1; i < reader.Count(ResourceType.Font); i++)
        {
            decoded += reader.GetFont(i) is { Height: > 0 } ? 1 : 0;
        }

        for (int i = 1; i < reader.Count(ResourceType.Menu); i++)
        {
            decoded += reader.GetMenu(i) is null ? 0 : 1;
        }

        Assert.Equal(1783 + 246 + 29 + 49, decoded);
    }

    [Fact]
    public void MenusHoldTheVerbs()
    {
        if (Rtz() is not var (game, _))
        {
            return;
        }

        using var reader = new ResourceReader(game.Open("rtzcd.prj"));
        var menu = Enumerable.Range(1, reader.Count(ResourceType.Menu) - 1).Select(reader.GetMenu).First(m => m is not null)!;

        Assert.Equal("cancel", menu.GetString(0));
        Assert.Equal("examine", menu.GetString(8));
    }

    /// <summary>The CD's rtzcd.red unpacks to the V1.0 rtzcd.dat ScummVM's table knows.</summary>
    [Fact]
    public void RedArchivesUnpackToTheDatabase()
    {
        if (Rtz() is not var (game, _) || !game.Exists("rtzcd.red"))
        {
            return;
        }

        using var red = game.Open("rtzcd.red");
        var dat = RedReader.Load(red, "rtzcd.dat");

        Assert.NotNull(dat);
        Assert.Equal("e95c38ded389e39cfbf87a8cb250b12e", Md5.ComputeHex(dat.AsSpan(0, 5000)));
    }
}
