using Gue.Core.Input;
using Gue.ZVision.Files;
using Gue.ZVision.Scripting.Controls;

namespace Gue.ZVision.Tests;

/// <summary>Saving and restoring through the games' own screens, and the save format. The real-data tests skip without the data.</summary>
public class SaveTests
{
    [Theory]
    [InlineData("zork-nemesis", "znemesis", "mq10")]
    [InlineData("ZGI_DVD.iso", "zgi", "ps10")]
    public void AGameSavedOnTheSaveScreenRestoresOnTheRestoreScreen(string library, string gameId, string location)
    {
        if (GameLibrary.Path(library) is not { } path)
        {
            return;
        }

        var game = new Game(path, gameId);
        game.GoTo(location);
        // a key the saves hold that neither game uses: the ranges ScummVM keeps for its own scripts
        uint Marker = gameId == "zgi" ? 20500u : 30500u;
        game.Scripts.SetStateValue(Marker, 1234);

        // Ctrl+S: the save screen, with the state on the way in kept
        Key(game, Gue.Core.Input.Key.S, KeyModifiers.Ctrl);
        game.Play(20);
        Assert.StartsWith("gj", game.Scripts.CurrentLocation.ToString());
        game.Scripts.SetStateValue(Marker, 99);
        var save = Assert.Single(game.Scripts.ActiveControls.OfType<SaveControl>());
        Assert.True(save.IsSave);
        var slots = game.Scripts.ActiveControls.OfType<InputControl>().ToList();
        Assert.Equal(20, slots.Count);
        Assert.All(slots, s => Assert.Equal(string.Empty, s.Text));

        // the first slot starts with the typing; another clicked takes it, and the game's keys are
        // off meanwhile (the first one's focus from the script leaves them on, as in ScummVM)
        Assert.True(slots[0].Focused);
        var first = slots[1];
        Click(game, first);
        Assert.True(first.Focused);
        Assert.False(slots[0].Focused);
        Assert.False(game.Engine.GameKeymapEnabled);
        foreach (char c in "My game")
        {
            game.Host.Input.Push(InputEvent.KeyDown(c == ' ' ? Gue.Core.Input.Key.Space : Gue.Core.Input.Key.A + (char.ToUpperInvariant(c) - 'A'), ascii: c));
            game.Play(2);
        }

        Assert.Equal("My game", first.Text);
        Key(game, Gue.Core.Input.Key.Return);

        // "Game saved." for two seconds, then back where the player was
        Assert.NotNull(game.Engine.SubtitleManager.ShownText);
        game.Play(150);
        Assert.Equal(location, game.Scripts.CurrentLocation.ToString());
        Assert.True(game.Engine.GameKeymapEnabled);
        string saved = Assert.Single(game.Host.Saves.List(gameId));
        int slot = int.Parse(saved[(gameId.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture);

        // the header names it; the state is the one before the save screen
        using (var file = game.Engine.SaveManager.GetSlotFile(slot)!)
        {
            var header = game.Engine.SaveManager.ReadSaveGameHeader(file)!;
            Assert.Equal((2, "My game"), (header.Version, header.SaveName));
        }

        // Ctrl+R: the restore screen shows the name; clicking it restores the game
        game.Scripts.SetStateValue(Marker, 5);
        Key(game, Gue.Core.Input.Key.R, KeyModifiers.Ctrl);
        game.Play(20);
        Assert.StartsWith("gj", game.Scripts.CurrentLocation.ToString());
        var restore = Assert.Single(game.Scripts.ActiveControls.OfType<SaveControl>());
        Assert.False(restore.IsSave);
        var named = Assert.Single(game.Scripts.ActiveControls.OfType<InputControl>(), i => i.Text.Length > 0);
        Assert.Equal("My game", named.Text);
        Click(game, named);
        game.Play(20);
        Assert.Equal(location, game.Scripts.CurrentLocation.ToString());
        Assert.Equal(1234, game.Scripts.GetStateValue(Marker));
    }

    private static void Key(Game game, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        game.Host.Input.Push(InputEvent.KeyDown(key, modifiers));
        game.Host.Input.Push(InputEvent.KeyUp(key, modifiers));
        game.Play(2);
    }

    private static void Click(Game game, InputControl input)
    {
        var rect = input.TextRectangle;
        var point = game.Screen(rect.Left + 4, rect.Top + 4);
        game.Mouse(InputEventType.MouseMove, point);
        game.Mouse(InputEventType.MouseDown, point);
        game.Mouse(InputEventType.MouseUp, point);
        game.Play(2);
    }
}
