using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.ZVision.Detection;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;

namespace Gue.ZVision.Tests;

/// <summary>The renderer's parts on their own, and the real games' screens. The real-data tests skip without the data.</summary>
public class RenderTests
{
    [Fact]
    public void RectanglesClipAsCommonRectDoes()
    {
        // each edge is pinned inside, so a rectangle wholly outside becomes an empty one on the edge
        Assert.Equal(new ZRect(10, 0, 20, 5), new ZRect(10, -5, 20, 5).Clip(ZRect.FromSize(30, 30)));
        Assert.True(new ZRect(40, 0, 50, 10).Clip(ZRect.FromSize(30, 30)).IsEmpty);
        Assert.Equal(new ZRect(30, 0, 30, 10), new ZRect(40, 0, 50, 10).Clip(ZRect.FromSize(30, 30)));
        Assert.Equal(new ZRect(5, 5, 20, 20), new ZRect(5, 5, 10, 10).Extend(new ZRect(15, 15, 20, 20)));
        Assert.False(new ZRect(0, 0, 10, 10).Intersects(new ZRect(10, 0, 20, 10)));
    }

    [Fact]
    public void ThePanoramaWarpLeavesTheCentreAndBendsTheEdgesSymmetrically()
    {
        var table = new RenderTable(512, 320);
        table.SetRenderState(RenderState.Panorama);
        table.GenerateRenderTable();

        // the centre column comes from where it is; the edges from nearer the middle of a wider strip
        Assert.Equal((256, 160), table.ConvertWarpedCoordToFlatCoord(256, 160));
        var (leftX, leftY) = table.ConvertWarpedCoordToFlatCoord(0, 0);
        var (rightX, rightY) = table.ConvertWarpedCoordToFlatCoord(511, 0);
        Assert.Equal(511 - leftX, rightX);
        Assert.Equal(leftY, rightY);
        Assert.True(leftX > 0 && leftY > 0);
    }

    [Fact]
    public void ATiltKeepsItsViewInsideTheImage()
    {
        // Nemesis's mc2e: angle 35 on a 512x320 window
        var table = new RenderTable(512, 320);
        table.SetRenderState(RenderState.Tilt);
        table.SetTiltFoV(35.0f);
        table.GenerateRenderTable();
        Assert.Equal(97.76, table.TiltGap, 2);

        // the top row comes from the gap above the centre, so a view centred at the gap stays in the image
        Assert.Equal(62, table.ConvertWarpedCoordToFlatCoord(256, 0).Y);
    }

    [Fact]
    public void TgaImagesAreReadBottomUpAndPanoramasTurnedRound()
    {
        // a 2x2 16-bit TGA stored bottom row first
        byte[] tga = [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 16, 0, 1, 0, 2, 0, 3, 0, 4, 0];
        var image = ImageReader.Decode(tga, transposed: false)!;
        Assert.Equal(new ushort[] { 3, 4, 1, 2 }, image.Data);

        // a panorama is stored on its side: width and height swap, pixels are read down the columns
        var turned = ImageReader.Decode([0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 1, 0, 16, 0x20, 1, 0, 2, 0, 3, 0], transposed: true)!;
        Assert.Equal((1, 3), (turned.Width, turned.Height));
        Assert.Equal(new ushort[] { 1, 2, 3 }, turned.Data);
    }

    [Fact]
    public void ColourKeyedBlitsLeaveTheKeyOut()
    {
        var source = new Surface555(2, 1);
        source.Data[0] = 5;
        source.Data[1] = 9;
        var target = new Surface555(3, 1);
        target.Fill(7);
        RenderManager.BlitSurfaceToSurface(source, ZRect.Empty, target, 1, 0, 5);
        Assert.Equal(new ushort[] { 7, 7, 9 }, target.Data);

        // a blit off the left edge starts at the part still on the surface
        RenderManager.BlitSurfaceToSurface(source, ZRect.Empty, target, -1, 0);
        Assert.Equal(new ushort[] { 9, 7, 9 }, target.Data);
    }

    private sealed class Game
    {
        public Game(string path, string gameId)
        {
            var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(path)
                .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
                .Single(f => f.Game.GameId == gameId);
            Host = new HeadlessHost();
            Engine = new ZVisionEngine(Host, container, game);
            Engine.Initialize();
        }

        public HeadlessHost Host { get; }

        public ZVisionEngine Engine { get; }

        public int ViewPos => Engine.ScriptManager.GetStateValue(StateKey.ViewPos);

        public void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Assert.True(Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60)).Continue);
            }
        }

        public void GoTo(string location)
        {
            Tests.Game.SkipVideos(Host, Engine, Play);
            Engine.ScriptManager.ChangeLocation(new Location(location[0], location[1], location[2], location[3]));
            Play(10);
            Tests.Game.SkipVideos(Host, Engine, Play);
        }
    }

    [Fact]
    public void NemesisTitleScreenIsItsImage()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.Play(60);
        Tests.Game.SkipVideos(game.Host, game.Engine, game.Play);
        game.Play(10);
        var renderManager = game.Engine.RenderManager;
        Assert.Equal(RenderState.Flat, renderManager.RenderTable.State);

        // the working window shows the title picture as it is, and the frame went to the host in true colour
        var image = ImageReader.Read(game.Engine.Files, "u000b61c.tga", transposed: false)!;
        var window = renderManager.WorkingArea;
        for (int y = 0; y < window.Height; y++)
        {
            Assert.Equal(image.Row(y).ToArray(), renderManager.Screen.Row(window.Top + y).Slice(window.Left, window.Width).ToArray());
        }

        var frame = game.Host.Graphics.LastTrueColorFrame!;
        Assert.Equal(Surface555.ToXrgb(image[100, 100]), frame[window.Left + 100, window.Top + 100]);
    }

    [Fact]
    public void ThePanoramaTurnsWithTheMouseAndTheArrowKeys()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.Play(30);
        game.GoTo("ta30");
        var renderManager = game.Engine.RenderManager;
        Assert.Equal(RenderState.Panorama, renderManager.RenderTable.State);
        Assert.Equal(1440, renderManager.BackgroundWidth);
        int start = game.ViewPos;

        // the mouse at the right edge turns right, the right-arrow cursor shown
        var window = renderManager.WorkingArea;
        game.Host.Input.Push(InputEvent.MouseMove(window.Right - 5, window.Top + 100));
        game.Play(30);
        Assert.Equal(CursorIndex.Right, game.Engine.CursorManager.CurrentCursorId);
        int turned = (game.ViewPos - start + 1440) % 1440;
        Assert.InRange(turned, 100, 500);

        // in the middle it stops
        game.Host.Input.Push(InputEvent.MouseMove(window.Left + window.Width / 2, window.Top + 100));
        game.Play(2);
        int stopped = game.ViewPos;
        game.Play(10);
        Assert.Equal(stopped, game.ViewPos);
        Assert.Equal(CursorIndex.Idle, game.Engine.CursorManager.CurrentCursorId);

        // the left arrow turns left until it is let go: 5 * 2 / 2 a frame
        game.Host.Input.Push(InputEvent.KeyDown(Key.Left));
        game.Play(10);
        game.Host.Input.Push(InputEvent.KeyUp(Key.Left));
        game.Play(5);
        Assert.Equal((stopped - 50 + 1440) % 1440, game.ViewPos);
    }

    [Fact]
    public void ATiltViewStartsInsideItsImage()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.Play(30);
        game.GoTo("mc2e");
        Assert.Equal(RenderState.Tilt, game.Engine.RenderManager.RenderTable.State);
        Assert.Equal((512, 640), (game.Engine.RenderManager.BackgroundWidth, game.Engine.RenderManager.BackgroundHeight));
        Assert.Equal(97, game.ViewPos);
    }

    [Theory]
    [InlineData("zork-nemesis", "znemesis")]
    [InlineData("ZGI_DVD.iso", "zgi")]
    public void TheCursorsAreThere(string folder, string gameId)
    {
        if (GameLibrary.Path(folder) is not { } path)
        {
            return;
        }

        var game = new Game(path, gameId);
        var cursor = game.Engine.CursorManager.Current;
        Assert.True(cursor.Surface.Width > 0 && cursor.Surface.Height > 0);

        // pressing a button shows the pushed cursor
        game.Engine.CursorManager.CursorDown(true);
        Assert.NotSame(cursor, game.Engine.CursorManager.Current);
        Assert.True(game.Engine.CursorManager.Current.Surface.Width > 0);
    }
}
