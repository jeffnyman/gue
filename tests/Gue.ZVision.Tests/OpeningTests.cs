using Gue.Core.Hosting;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;

namespace Gue.ZVision.Tests;

/// <summary>
/// The games' openings run through their scripts, a control's state set where the player would
/// click it (the controls come with stage Z3). Skipped without the data.
/// </summary>
public class OpeningTests
{
    private sealed class Run
    {
        public Run(string path, string gameId)
        {
            var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(path)
                .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
                .Single(f => f.Game.GameId == gameId);
            Engine = new ZVisionEngine(new HeadlessHost(), container, game)
            {
                LocationTrace = location => Locations.Add(location.ToString()),
            };
            Engine.Initialize();
        }

        public ZVisionEngine Engine { get; }

        public List<string> Locations { get; } = [];

        public void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Assert.True(Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60)).Continue);
            }
        }

        /// <summary>What a click on a push toggle does: its key set to 1.</summary>
        public void Press(uint control) => Engine.ScriptManager.SetStateValue(control, 1);
    }

    [Fact]
    public void NemesisStartsANewGameFromItsTitleScreen()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // the title screen after its video, waiting on New Game, Restore and Quit
        var run = new Run(path, "znemesis");
        run.Play(60);
        Assert.Equal(["gary"], run.Locations);
        Assert.Equal(["u000a51c.avi"], run.Engine.VideosPassedOver);
        Assert.Equal("u000b61c.tga", run.Engine.RenderManager.BackgroundImage);
        Assert.Equal(7, run.Engine.MenuBarEnabled);

        // New Game: the opening video, and the first panorama of the Temple of Agrippa
        run.Press(23167);
        run.Play(60);
        Assert.Equal(["gary", "gjg0", "ta30"], run.Locations);
        Assert.Equal(["u000a51c.avi", "t000a11c.avi"], run.Engine.VideosPassedOver);
        Assert.Equal("ta30s11c.tga", run.Engine.RenderManager.BackgroundImage);
        Assert.Equal(RenderState.Panorama, run.Engine.RenderManager.RenderTable.State);
        Assert.NotEmpty(run.Engine.ScriptManager.ActiveControls);
    }

    [Fact]
    public void GrandInquisitorStartsANewGameFromItsTitleScreen()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } path)
        {
            return;
        }

        // the logo video, then the title screen
        var run = new Run(path, "zgi");
        run.Play(60);
        Assert.Equal(["gary"], run.Locations);
        Assert.Equal(["g000m991.avi"], run.Engine.VideosPassedOver);
        Assert.Equal("gjmnf011.tga", run.Engine.RenderManager.BackgroundImage);

        // New Game: the button drawn pressed, a second's wait, the video, and Port Foozle
        run.Press(5815);
        run.Play(30);
        Assert.Equal([("gjmnv021.tga", 16, 118)], run.Engine.RenderManager.PartialImages);
        Assert.Equal(["gary"], run.Locations);
        run.Play(60);
        Assert.Equal(["gary", "ps10"], run.Locations);
        Assert.Equal(["g000m991.avi", "g000m411.avi"], run.Engine.VideosPassedOver);
        Assert.Equal(874u, run.Engine.ScriptManager.CurrentLocation.Offset);
        Assert.Equal(RenderState.Panorama, run.Engine.RenderManager.RenderTable.State);
    }
}
