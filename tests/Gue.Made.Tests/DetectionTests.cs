using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made;
using Gue.Made.Detection;

namespace Gue.Made.Tests;

public class DetectionTests
{
    [Fact]
    public void UnknownDataIsNotDetected()
    {
        var game = new MemoryGameContainer("fake")
            .Add("rtzcd.dat", new byte[536064])
            .Add("rtzcd.prj", new byte[16]);

        Assert.Empty(new MadeEngineProvider().Detect(game));
    }

    [Theory]
    [InlineData(nameof(MadeFeatures.Cd), "rtzcd.dat", "rtzcd.prj")]
    [InlineData(nameof(MadeFeatures.CdCompressed), "rtzcd.red", "rtzcd.prj")]
    [InlineData(nameof(MadeFeatures.Floppy), "rtz.dat", "rtz.prj")]
    [InlineData(nameof(MadeFeatures.Demo), "demo.dat", "demo.prj")]
    public void EachReleaseOpensTheFilesScummVmOpens(string featuresName, string database, string resources)
    {
        var features = Enum.Parse<MadeFeatures>(featuresName);
        Assert.Equal((database, resources), MadeEngine.DataFiles(features));
    }

    /// <summary>The DOS install keeps rtzcd.prj on the CD; detection passes over it to the folder with both.</summary>
    [Fact]
    public void RealGameIsFoundInTheFolderThatHasItsResources()
    {
        var root = GameLibrary.Folder("return-to-zork");
        if (root is null)
        {
            return;
        }

        var found = new EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root);

        Assert.NotNull(found);
        var (container, games) = found.Value;
        Assert.True(container.Exists("rtzcd.prj"));
        Assert.All(games, g => Assert.Equal("rtz", g.GameId));
        var first = Assert.IsType<MadeDetectedGame>(games[0]);
        Assert.Equal(MadeFeatures.Cd, first.Description.Features);
    }
}
