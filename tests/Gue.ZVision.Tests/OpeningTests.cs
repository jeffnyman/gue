using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting.Controls;

namespace Gue.ZVision.Tests;

/// <summary>
/// The games' openings run through their scripts, the title screens' buttons clicked with the
/// mouse. Skipped without the data.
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
            Engine = new ZVisionEngine(Host, container, game)
            {
                LocationTrace = location => Locations.Add(location.ToString()),
            };
            Engine.Initialize();
        }

        public HeadlessHost Host { get; } = new();

        public ZVisionEngine Engine { get; }

        public List<string> Locations { get; } = [];

        public void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Assert.True(Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60)).Continue);
            }
        }

        /// <summary>The mouse moved to the middle of a push toggle's hotspot, which shows its cursor, and clicked there.</summary>
        public void Click(uint control)
        {
            var toggle = Assert.IsType<PushToggleControl>(Engine.ScriptManager.GetControl(control));
            var hotspot = toggle.Hotspots[0];
            var area = Engine.RenderManager.WorkingArea;
            int x = area.Left + (hotspot.Left + hotspot.Right) / 2;
            int y = area.Top + (hotspot.Top + hotspot.Bottom) / 2;
            Host.Input.Push(InputEvent.MouseMove(x, y));
            Play(1);
            Assert.NotEqual(CursorIndex.Idle, Engine.CursorManager.CurrentCursorId);
            Host.Input.Push(InputEvent.MouseDown(MouseButton.Left, x, y));
            Host.Input.Push(InputEvent.MouseUp(MouseButton.Left, x, y));
        }
    }

    [Fact]
    public void NemesisStartsANewGameFromItsTitleScreen()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // the title video plays out with its sound, the game's clock standing still
        var run = new Run(path, "znemesis");
        run.Play(60);
        Assert.True(run.Engine.VideoIsPlaying);
        var area = run.Engine.RenderManager.WorkingArea;
        var screen = run.Engine.RenderManager.Screen.SubArea(area);
        Assert.True(Enumerable.Range(0, area.Height).Sum(y => screen.Row(y).ToArray().Count(p => p != 0)) > area.Width * area.Height / 4);
        int ticks = 60;
        bool sound = false;
        while (run.Engine.VideoIsPlaying && ticks < 60 * 120)
        {
            run.Play(1);
            if (++ticks % 30 == 0)
            {
                sound |= run.Host.Audio.Pull(441).Any(x => x != 0);
            }
        }

        Assert.True(sound);
        Assert.InRange(ticks, 60 * 5, 60 * 119);

        // the title screen, waiting on New Game, Restore and Quit
        run.Play(10);
        Assert.Equal(["gary"], run.Locations);
        Assert.Equal(["u000a51c.avi"], run.Engine.VideosPlayed);
        Assert.Equal("u000b61c.tga", run.Engine.RenderManager.BackgroundImage);
        Assert.Equal(7, run.Engine.MenuBarEnabled);

        // New Game: the opening video, skipped, and the first panorama of the Temple of Agrippa
        run.Click(23167);
        run.Play(30);
        Game.SkipVideos(run.Host, run.Engine, run.Play);
        run.Play(30);
        Assert.Equal(["gary", "gjg0", "ta30"], run.Locations);
        Assert.Equal(["u000a51c.avi", "t000a11c.avi"], run.Engine.VideosPlayed);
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

        // the logo video, skipped, then the title screen
        var run = new Run(path, "zgi");
        run.Play(30);
        Game.SkipVideos(run.Host, run.Engine, run.Play);
        run.Play(30);
        Assert.Equal(["gary"], run.Locations);
        Assert.Equal(["g000m991.avi"], run.Engine.VideosPlayed);
        Assert.Equal("gjmnf011.tga", run.Engine.RenderManager.BackgroundImage);

        // New Game: the button drawn pressed, a second's wait, the video, and Port Foozle
        run.Click(5815);
        run.Play(30);
        Assert.Equal([("gjmnv021.tga", 16, 118)], run.Engine.RenderManager.PartialImages);
        Assert.Equal(["gary"], run.Locations);
        run.Play(60);
        Assert.True(run.Engine.VideoIsPlaying);
        Game.SkipVideos(run.Host, run.Engine, run.Play);
        run.Play(30);
        Assert.Equal(["gary", "ps10"], run.Locations);
        Assert.Equal(["g000m991.avi", "g000m411.avi"], run.Engine.VideosPlayed);
        Assert.Equal(874u, run.Engine.ScriptManager.CurrentLocation.Offset);
        Assert.Equal(RenderState.Panorama, run.Engine.RenderManager.RenderTable.State);
    }
}
