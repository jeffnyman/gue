using System.Text;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;

namespace Gue.ZVision.Tests;

/// <summary>The search ScummVM's initializePath and loadZix set up, on a hand-built disc layout.</summary>
public class GameFilesTests
{
    private const string Zix = """
        007575
        0 g:\.. zgi_dvd ' Zork Grand Inquisitor DVD
        ----------------------------
        DIR: .
        DIR: .\scripts.zfs
        DIR: .\zgi_mx
        CD0: zgi\zassetsc\global
        CD0: zgi\missing
        ----------------------------
        1 scripts.zfs
        1 setup.exe
        2 c000h01q.raw
        3 a.tga
        3 nothere.tga
        9 beyond.tga
        """;

    /// <summary>The DVD's arrangement: the game in ZGI/zgi_e, art in a folder beside it.</summary>
    private static MemoryGameContainer Disc()
    {
        var scripts = ZfsArchiveTests.Build([1, 2, 3, 4], ("x.scr", "from the archive"u8.ToArray()), ("y.scr", "only in the archive"u8.ToArray()));
        return new MemoryGameContainer("disc")
            .Add("ZGI/zgi_e/inquis.zix", Encoding.Latin1.GetBytes(Zix))
            .Add("ZGI/zgi_e/scripts.zfs", scripts)
            .Add("ZGI/zgi_e/addon/x.scr", "from the addon folder"u8.ToArray())
            .Add("ZGI/zgi_e/zgi_mx/c000h01q.src", "the alternative"u8.ToArray())
            .Add("ZGI/zassetsc/global/a.tga", "art"u8.ToArray());
    }

    private static GameFiles Open() => GameFiles.Open(new SubfolderGameContainer(Disc(), "ZGI/zgi_e"), ZVisionGameId.GrandInquisitor);

    private static string Text(GameFiles files, string name) => Encoding.ASCII.GetString(files.ReadAllBytes(name));

    [Fact]
    public void FindsFoldersBesideTheGameFromTheTopOfTheDisc()
    {
        var files = Open();

        Assert.Equal("INQUIS.ZIX", files.ZixFile);
        Assert.Equal("art", Text(files, "A.TGA"));
        Assert.Contains("ZGI/zassetsc/global", files.Folders);
        Assert.Equal(["zgi/missing"], files.MissingDirectories);
    }

    [Fact]
    public void AddonsComeBeforeArchives()
    {
        var files = Open();

        Assert.Equal("from the addon folder", Text(files, "x.scr"));
        Assert.Equal("only in the archive", Text(files, "y.scr"));
        Assert.Single(files.Archives);
    }

    [Fact]
    public void ListedFilesAreCheckedExceptTheProgramsAndOtherDiscs()
    {
        // setup.exe is excluded, beyond.tga names a folder line that is not there, and
        // c000h01q.raw may come as its .src alternative
        Assert.Equal(["nothere.tga"], Open().MissingFiles);
    }

    [Fact]
    public void TheSrcAlternativeStandsInWhenAllowed()
    {
        var files = Open();

        Assert.False(files.Exists("c000h01q.raw"));
        Assert.True(files.Exists("c000h01q.raw", allowSrc: true));
        using var stream = files.OpenFile("c000h01q.raw", allowSrc: true);
        Assert.NotNull(stream);
        Assert.Equal(15, stream.Length);
        Assert.Null(files.OpenFile("c000h01q.raw"));
    }

    [Fact]
    public void WithoutItsIndexTheGameCannotBeOpened()
    {
        var tree = new MemoryGameContainer("empty").Add("zgi/scripts.zfs", ZfsArchiveTests.Build([0, 0, 0, 0], ("x.scr", [1])));
        Assert.Throws<FileNotFoundException>(() => GameFiles.Open(new SubfolderGameContainer(tree, "zgi"), ZVisionGameId.GrandInquisitor));
    }

    [Theory]
    [InlineData("tv1eb11c.tga", "*.tga", true)]
    [InlineData("TV1EB11C.TGA", "*.tga", true)]
    [InlineData("readpath.txt", "*path*.txt", true)]
    [InlineData("----------------------------", "----------*", true)]
    [InlineData("CD0: zassets", "CD1:*", false)]
    [InlineData("a.raw", "?.raw", true)]
    [InlineData("ab.raw", "?.raw", false)]
    public void MatchStringHasWildcardsAndIgnoresCase(string text, string pattern, bool matches)
        => Assert.Equal(matches, GameFiles.MatchString(text, pattern));

    [Theory]
    [InlineData("c000h01q.raw", "c000h01q.src")]
    [InlineData("zgi_mx/em00h11p.raw", "zgi_mx/em00h11p.src")]
    public void SrcPathReplacesTheExtension(string name, string expected) => Assert.Equal(expected, GameFiles.SrcPath(name));
}
