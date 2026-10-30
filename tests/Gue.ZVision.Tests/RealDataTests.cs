using System.Buffers.Binary;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;

namespace Gue.ZVision.Tests;

/// <summary>
/// Detection and file access on the real data: Zork Nemesis as ScummVM wants it on disk, and both
/// games on the Grand Inquisitor DVD image. Skipped without the data.
/// </summary>
public class RealDataTests
{
    private static EngineRegistry Registry() => new EngineRegistry().Add(new ZVisionEngineProvider());

    private static (IGameContainer Container, ZVisionDetectedGame Game) Find(string path, string gameId)
        => Registry().DetectAt(path)
            .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
            .Single(f => f.Game.GameId == gameId);

    /// <summary>A TGZ image's size, and its pixels unpacked: the check that the LZSS output is the size the header gives.</summary>
    private static (int Width, int Height, byte[] Pixels) Tgz(byte[] data)
    {
        Assert.Equal(0x54475A00u, BinaryPrimitives.ReadUInt32BigEndian(data));
        int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        var stream = new LzssReadStream(new MemoryStream(data, 16, data.Length - 16));
        var pixels = new byte[size];
        Assert.Equal(size, stream.Read(pixels));
        return (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12)), pixels);
    }

    [Fact]
    public void NemesisIsFoundInTheCopyWithItsArtNotTheInstall()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } folder)
        {
            return;
        }

        // the DOS install at the top has the script archives, but its art is on the CD images
        var (container, game) = Find(folder, "znemesis");
        Assert.Equal("scummvm", container.Name);
        Assert.Equal(ZVisionGameId.Nemesis, game.Description.Game);
        Assert.Equal("en", game.Language);

        var files = GameFiles.Open(container, ZVisionGameId.Nemesis);
        Assert.Equal("MEDIUM.ZIX", files.ZixFile);
        Assert.Empty(files.MissingDirectories);
        Assert.Empty(files.MissingFiles);
        Assert.Equal(8, files.Archives.Count());
    }

    [Fact]
    public void EveryFileInNemesisArchivesReads()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } folder)
        {
            return;
        }

        var (container, _) = Find(folder, "znemesis");
        var files = GameFiles.Open(container, ZVisionGameId.Nemesis);
        int count = 0;
        foreach (var archive in files.Archives)
        {
            foreach (var entry in archive.Entries)
            {
                Assert.Equal(entry.Size, (uint)archive.Read(entry.Name)!.Length);
                count++;
            }
        }

        Assert.Equal(1469, count);

        // the scripts are text once un-XORed
        var script = System.Text.Encoding.Latin1.GetString(files.ReadAllBytes("universe.scr"));
        Assert.Contains("puzzle:", script);
    }

    [Fact]
    public void NemesisImagesUnpackToTheirSize()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } folder)
        {
            return;
        }

        var (container, _) = Find(folder, "znemesis");
        var files = GameFiles.Open(container, ZVisionGameId.Nemesis);

        // a panorama, stored on its side, and a still
        var (width, height, pixels) = Tgz(files.ReadAllBytes("ta20s11c.tga"));
        Assert.Equal((320, 1440), (width, height));
        Assert.Equal(width * height * 2, pixels.Length);
        (width, height, _) = Tgz(files.ReadAllBytes("tv1eb11c.tga"));
        Assert.Equal((512, 320), (width, height));
    }

    [Fact]
    public void BothGamesAreFoundOnTheGrandInquisitorDvd()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } iso)
        {
            return;
        }

        var found = Registry().DetectAt(iso);
        var games = found.SelectMany(f => f.Games).Cast<ZVisionDetectedGame>().ToList();
        Assert.Equal(["zgi", "znemesis"], games.Select(g => g.GameId));
        Assert.Equal(ZVisionFeatures.Dvd, games[0].Description.Features);
        Assert.Equal(["zgi_e", "nemesis"], found.Select(f => f.Container.Name));

        foreach (var (container, list) in found)
        {
            var files = GameFiles.Open(container, ((ZVisionDetectedGame)list[0]).Description.Game);
            Assert.Empty(files.MissingDirectories);
            Assert.Empty(files.MissingFiles);
        }
    }

    [Fact]
    public void GrandInquisitorReadsFromTheImage()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } iso)
        {
            return;
        }

        var (container, _) = Find(iso, "zgi");
        var files = GameFiles.Open(container, ZVisionGameId.GrandInquisitor);
        Assert.Equal(["cursor.zfs", "death.zfs", "scripts.zfs", "subtitle.zfs"], files.Archives.Select(a => a.Name).Order());
        Assert.Equal(439, files.Archives.Single(a => a.Name == "scripts.zfs").Entries.Count);

        var (width, height, _) = Tgz(files.ReadAllBytes("g000f011.tga"));
        Assert.Equal((640, 344), (width, height));
    }
}
