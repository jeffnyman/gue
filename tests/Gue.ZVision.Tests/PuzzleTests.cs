using Gue.Core.Input;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Controls;

namespace Gue.ZVision.Tests;

/// <summary>
/// Nemesis's puzzles of the controls the walkthroughs do not reach yet, solved where they are as
/// the scripts want them solved: the safe, the mask slots, the painting and the hot movie.
/// Skipped without the game data.
/// </summary>
public class PuzzleTests
{
    private static void Click(Game game, (int X, int Y) point)
    {
        game.Mouse(InputEventType.MouseMove, point);
        game.Mouse(InputEventType.MouseDown, point);
        game.Mouse(InputEventType.MouseUp, point);
        game.Play(2);
    }

    private static void PlayUntil(Game game, Func<bool> condition, int ticks)
    {
        for (int i = 0; i < ticks && !condition(); i++)
        {
            game.Play(1);
        }
    }

    [Fact]
    public void NemesisAsylumSafeOpensToItsCombination()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // ac4g's safe: 36, 24, 36, 20, 18, each counted by its own puzzle when the dial stops there
        var game = new Game(path, "znemesis");
        game.GoTo("ac4g");
        game.Play(30);
        var safe = Assert.IsType<SafeControl>(game.Scripts.GetControl(6643));
        int counter = 0;
        foreach (short number in new short[] { 36, 24, 36, 20, 18 })
        {
            // a point on the ring that turns the dial to the number
            var point = Enumerable.Range(0, 360)
                .Select(a => (X: safe.Center.X + (int)Math.Round(45 * Math.Sin(a * Math.PI / 180)), Y: safe.Center.Y - (int)Math.Round(45 * Math.Cos(a * Math.PI / 180))))
                .First(p => safe.StateAfterClick(p) == number);
            Click(game, game.Screen(point.X, point.Y));
            PlayUntil(game, () => game.Scripts.GetStateValue(6643) == number, 600);
            game.Play(5);
            Assert.Equal(number, game.Scripts.GetStateValue(6643));
            Assert.Equal(++counter, game.Scripts.GetStateValue(6682));
        }

        // the handle, now there: the safe opens and the view moves inside
        Assert.Equal(PuzzleFlags.None, game.Scripts.GetStateFlag(6674) & PuzzleFlags.Disabled);
        var handle = Assert.IsType<PushToggleControl>(game.Scripts.GetControl(6674)).Hotspots[0];
        Click(game, game.Screen((handle.Left + handle.Right) / 2, (handle.Top + handle.Bottom) / 2));
        PlayUntil(game, () => game.Scripts.CurrentLocation.ToString() == "ac4h", 60 * 20);
        Assert.Equal("ac4h", game.Scripts.CurrentLocation.ToString());
    }

    [Fact]
    public void NemesisMaskSlotsSwapTheirMasks()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // me1e's two slots hold masks 60 and 63; taken out, swapped with the one in hand, and put
        // back, each drawn in its slot
        var game = new Game(path, "znemesis");
        game.GoTo("me1e");
        game.Play(10);
        var first = game.Screen(250, 110);
        var second = game.Screen(250, 175);
        var background = game.Engine.RenderManager.BackgroundImageSurface;
        var before = background.Clone();
        Assert.Equal((60, 63), (game.Scripts.GetStateValue(12958), game.Scripts.GetStateValue(12959)));

        Click(game, first);
        Assert.Equal((0, 60), (game.Scripts.GetStateValue(12958), game.Scripts.GetStateValue(StateKey.InventoryItem)));
        Click(game, second);
        Assert.Equal((60, 63), (game.Scripts.GetStateValue(12959), game.Scripts.GetStateValue(StateKey.InventoryItem)));
        Click(game, first);
        Assert.Equal((63, 0), (game.Scripts.GetStateValue(12958), game.Scripts.GetStateValue(StateKey.InventoryItem)));
        game.Play(5);
        Assert.NotEqual(before.Data, background.Data);
    }

    [Fact]
    public void NemesisPaintingShowsWhereTheBrushGoes()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // ch4g: the brush taken from the ledge under the easel, then dragged across the canvas,
        // which shows the hidden painting where it goes
        var game = new Game(path, "znemesis");
        game.GoTo("ch4g");
        game.Play(10);
        var brush = Assert.IsType<PushToggleControl>(game.Scripts.GetControl(11104)).Hotspots[0];
        Click(game, game.Screen((brush.Left + brush.Right) / 2, (brush.Top + brush.Bottom) / 2));
        Assert.Equal(28, game.Scripts.GetStateValue(StateKey.InventoryItem));

        var canvas = ZRect.At(150, 25, 210, 263);
        var background = game.Engine.RenderManager.BackgroundImageSurface;
        var before = background.SubArea(canvas).Clone();
        var start = game.Screen(170, 140);
        game.Mouse(InputEventType.MouseMove, start);
        Assert.NotEqual(CursorIndex.Idle, game.Engine.CursorManager.CurrentCursorId);
        game.Mouse(InputEventType.MouseDown, start);
        game.Play(2);
        for (int x = 170; x < 340; x += 4)
        {
            game.Mouse(InputEventType.MouseMove, game.Screen(x, 140));
        }

        game.Mouse(InputEventType.MouseUp, game.Screen(340, 140));
        game.Play(5);
        var after = background.SubArea(canvas).Clone();
        int changed = Enumerable.Range(0, before.Data.Length).Count(i => before.Data[i] != after.Data[i]);
        Assert.InRange(changed, 500, canvas.Width * canvas.Height / 2);

        // the rows the brush never came near are as they were
        Assert.Equal(before.Row(10).ToArray(), after.Row(10).ToArray());
    }

    [Fact]
    public void NemesisSubmergedRoomEscapesWhenTheHotMovieIsClickedInTime()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // vw3j: the room floods in a video; the way out, moving with it, clicked in time
        var game = new Game(path, "znemesis");
        game.GoTo("vw3j");
        var movie = Assert.IsType<HotMovieControl>(game.Scripts.GetControl(19281));
        PlayUntil(game, () => !movie.CurrentHotspot.IsEmpty, 60 * 30);
        var spot = movie.CurrentHotspot;
        Assert.False(spot.IsEmpty);
        var point = game.Screen((spot.Left + spot.Right) / 2, (spot.Top + spot.Bottom) / 2);
        game.Mouse(InputEventType.MouseMove, point);
        Assert.Equal(CursorIndex.Active, game.Engine.CursorManager.CurrentCursorId);
        game.Mouse(InputEventType.MouseDown, point);
        game.Mouse(InputEventType.MouseUp, point);
        PlayUntil(game, () => game.Scripts.CurrentLocation.ToString() == "vw3l", 60 * 10);
        Assert.Equal("vw3l", game.Scripts.CurrentLocation.ToString());
    }

    [Fact]
    public void NemesisSubmergedRoomDrownsThePlayerWhoWaits()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        // the same, the video let run out: the death screen
        var game = new Game(path, "znemesis");
        game.GoTo("vw3j");
        PlayUntil(game, () => game.Scripts.CurrentLocation.ToString() == "gjde", 60 * 60);
        Assert.Equal("gjde", game.Scripts.CurrentLocation.ToString());
        Assert.Equal(2, game.Scripts.GetStateValue(19281));
    }
}
