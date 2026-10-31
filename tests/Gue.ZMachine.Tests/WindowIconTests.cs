using System.Buffers.Binary;
using Gue.Core.Graphics;

namespace Gue.ZMachine.Tests;

/// <summary>
/// The icon a game's window carries, read from the Windows icon files the player embeds: a
/// hand-made icon, the player's own, and one for every story in the corpus when it is there.
/// </summary>
public class WindowIconTests
{
    [Fact]
    public void AnEightBitIconIsReadWithItsPaletteAndItsMask()
    {
        // two by two: red, green on the top row; blue, and a masked pixel below
        const int Side = 2;
        var file = new byte[6 + 16 + 40 + (256 * 4) + (4 * Side) + (4 * Side)];
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), 1);
        file[6] = Side;
        file[7] = Side;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(10), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(12), 8);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), file.Length - 22);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), 22);

        var bitmap = file.AsSpan(22);
        BinaryPrimitives.WriteInt32LittleEndian(bitmap, 40);
        BinaryPrimitives.WriteInt32LittleEndian(bitmap[4..], Side);
        BinaryPrimitives.WriteInt32LittleEndian(bitmap[8..], Side * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bitmap[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bitmap[14..], 8);
        var palette = bitmap[40..];
        palette[(1 * 4) + 2] = 0xFF; // 1 red, stored blue, green, red
        palette[(2 * 4) + 1] = 0xFF; // 2 green
        palette[3 * 4] = 0xFF;       // 3 blue
        var pixels = bitmap[(40 + 1024)..];
        pixels[0] = 3;               // the bottom row comes first
        pixels[4] = 1;
        pixels[5] = 2;
        var mask = pixels[(4 * Side)..];
        mask[0] = 0x40;              // the bottom row's second pixel is transparent

        var icon = WindowIcon.Read(file);

        Assert.NotNull(icon);
        Assert.Equal((2, 2), (icon.Width, icon.Height));
        Assert.Equal([0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0x00000000], icon.Argb);
    }

    [Fact]
    public void WhatIsNotAnIconIsNone()
    {
        Assert.Null(WindowIcon.Read([]));
        Assert.Null(WindowIcon.Read("\x89PNG\r\n\x1a\n"u8));
    }

    [Fact]
    public void EveryIconThePlayerCarriesIsRead()
    {
        var icons = Directory.GetFiles(IconFolder(), "*.ico");

        Assert.Equal(13, icons.Length);
        foreach (var path in icons)
        {
            var icon = WindowIcon.Read(File.ReadAllBytes(path));

            Assert.True(icon is { Width: >= 16, Height: >= 16 }, $"{path} was not read.");
            Assert.Contains(icon.Argb, pixel => pixel >> 24 != 0);
        }
    }

    [Fact]
    public void EveryStoryHasAnIconByTheFirstPartOfItsId()
    {
        var registry = new Gue.Core.Hosting.EngineRegistry().Add(new ZMachineEngineProvider());
        var missing = Corpus.StoryFiles()
            .Select(f => Path.GetDirectoryName(f)!)
            .Distinct()
            .SelectMany(folder => registry.DetectInDirectory(folder, maxDepth: 0)?.Games ?? [])
            .Select(g => g.GameId.Split('-')[0])
            .Where(name => !File.Exists(Path.Combine(IconFolder(), name + ".ico")))
            .ToList();

        Assert.Empty(missing);
    }

    // the player's icons, in the source above the test binaries
    private static string IconFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Gue.Player", "Icons");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("src/Gue.Player/Icons is not above the test binaries.");
    }
}
