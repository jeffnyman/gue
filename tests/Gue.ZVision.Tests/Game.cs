using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Detection;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Tests;

/// <summary>A real game run headless a tick at a time, with the mouse driven through the host's input.</summary>
internal sealed class Game
{
    public Game(string path, string gameId)
    {
        var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(path)
            .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
            .Single(f => f.Game.GameId == gameId);
        Host = new HeadlessHost(Log);
        Engine = new ZVisionEngine(Host, container, game);
        Engine.Initialize();
    }

    public ScriptTests.ListLog Log { get; } = new();

    public HeadlessHost Host { get; }

    public ZVisionEngine Engine { get; }

    public ScriptManager Scripts => Engine.ScriptManager;

    public void Play(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            Assert.True(Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60)).Continue);
        }
    }

    public void GoTo(string location)
    {
        Play(30);
        SkipVideos();
        Scripts.ChangeLocation(new Location(location[0], location[1], location[2], location[3]));
        Play(10);
        SkipVideos();
        Assert.Equal(location, Scripts.CurrentLocation.ToString());
    }

    /// <summary>Space until no video is playing, as a player skipping them would.</summary>
    public void SkipVideos() => SkipVideos(Host, Engine, Play);

    public static void SkipVideos(HeadlessHost host, ZVisionEngine engine, Action<int> play)
    {
        for (int i = 0; i < 20 && engine.VideoIsPlaying; i++)
        {
            host.Input.Push(InputEvent.KeyDown(Key.Space));
            host.Input.Push(InputEvent.KeyUp(Key.Space));
            play(10);
        }

        Assert.False(engine.VideoIsPlaying);
    }

    /// <summary>A point of a flat background image as a point on the screen.</summary>
    public (int X, int Y) Screen(int x, int y) => (Engine.RenderManager.WorkingArea.Left + x, Engine.RenderManager.WorkingArea.Top + y);

    public void Mouse(InputEventType type, (int X, int Y) point)
    {
        Host.Input.Push(type switch
        {
            InputEventType.MouseDown => InputEvent.MouseDown(MouseButton.Left, point.X, point.Y),
            InputEventType.MouseUp => InputEvent.MouseUp(MouseButton.Left, point.X, point.Y),
            _ => InputEvent.MouseMove(point.X, point.Y),
        });
        Play(1);
    }
}
