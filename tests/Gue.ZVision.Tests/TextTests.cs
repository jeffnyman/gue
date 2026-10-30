using Gue.Core.Input;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Controls;
using Gue.ZVision.Scripting.Effects;
using Gue.ZVision.Text;

namespace Gue.ZVision.Tests;

/// <summary>The games' text: strings, style tags, subtitles, messages, the menus and the typed text. The real-data tests skip without the data.</summary>
public class TextTests
{
    [Fact]
    public void WideLinesEndWithCarriageReturnLineFeedAndANul()
    {
        // "Hi" and "Yo", each ended; the stream's end then gives one more, empty, line
        byte[] data = [(byte)'H', 0, (byte)'i', 0, 0x0D, 0x0A, 0, (byte)'Y', 0, (byte)'o', 0, 0x0D, 0x0A, 0];
        Assert.Equal(["Hi", "Yo", ""], StringManager.ReadWideLines(data));

        // a last line without its end, and an odd byte at the end
        Assert.Equal(["Hi", "Y"], StringManager.ReadWideLines([(byte)'H', 0, (byte)'i', 0, 0x0D, 0x0A, 0, (byte)'Y', 0, 0x20]));
    }

    [Fact]
    public void StyleTagsSetTheFontColourAndJustification()
    {
        var state = new TextStyleState();
        Assert.Equal(("Arial", (short)12, TextJustification.Left), (state.FontName, state.Size, state.Justification));

        var changes = state.ParseStyle("FONT \"Times New Roman\" BOLD on POINT 22 RED 75 GREEN 100 BLUE 140 JUSTIFY center", 200);
        Assert.Equal(TextChange.FontType | TextChange.FontStyle, changes);
        Assert.Equal(("Times New Roman", (short)22, true, TextJustification.Center), (state.FontName, state.Size, state.Bold, state.Justification));
        Assert.Equal(Surface555.FromRgb(75, 100, 140), state.TextColor);

        // only a change counts; a font name as the tag's last word is not taken
        Assert.Equal(TextChange.None, state.ParseStyle("RED 75", 6));
        Assert.Equal(TextChange.FontType, state.ParseStyle("font Courier", 12));
        Assert.Equal("Times New Roman", state.FontName);
        Assert.Equal(TextChange.Newline | TextChange.HasStateBox, state.ParseStyle("NEWLINE statebox 123", 20));
        Assert.Equal(123, state.StateBox);

        // readAllStyles leaves the style the text ends with
        var all = new TextStyleState();
        all.ReadAllStyles("<FONT Garamond POINT 12 RED 0>Some text<BLUE 255 italic on>");
        Assert.Equal(("Garamond", (byte)0, (byte)255, true), (all.FontName, all.Red, all.Blue, all.Italic));
    }

    [Theory]
    [InlineData("zork-nemesis", "znemesis", "Game saved.")]
    [InlineData("ZGI_DVD.iso", "zgi", "")]
    public void TheGamesStringsAreRead(string library, string gameId, string saved)
    {
        if (GameLibrary.Path(library) is not { } path)
        {
            return;
        }

        var game = new Game(path, gameId);
        var strings = game.Engine.StringManager;
        Assert.StartsWith("<FONT", strings.GetTextLine(StringManager.ExitPrompt), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(saved, strings.GetTextLine(StringManager.Saved), StringComparison.Ordinal);
        Assert.Equal(string.Empty, strings.GetTextLine(99));
    }

    [Fact]
    public void TextIsWrappedAndJustifiedInItsStyle()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        var surface = new Surface555(200, 100);
        game.Engine.TextRenderer.DrawTextWithWordWrapping("<FONT Arial POINT 14 RED 255 GREEN 0 BLUE 0 JUSTIFY center>The quick brown fox jumps over the lazy dog", surface);

        // red only, on two lines, roughly centred
        var rows = Enumerable.Range(0, surface.Height).Where(y => surface.Row(y).ToArray().Any(p => p != 0)).ToList();
        Assert.True(rows.Count > 0);
        Assert.True(rows[^1] - rows[0] > 15, $"text from row {rows[0]} to {rows[^1]}");
        Assert.All(surface.Data.Where(p => p != 0), p => Assert.Equal(0, p & 0x3FF));
        var columns = Enumerable.Range(0, surface.Width).Where(x => Enumerable.Range(0, surface.Height).Any(y => surface[x, y] != 0)).ToList();
        Assert.InRange(columns[0] + columns[^1], 170, 230);
    }

    [Fact]
    public void ASoundsSubtitlesFollowItsPlayingTime()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } path)
        {
            return;
        }

        // cd10h68p.sub: line 1 of its text file from 0 to 6.7 s, in a rectangle under the working window
        var game = new Game(path, "zgi");
        game.GoTo("ps10");
        game.Scripts.KillSideFxType(ScriptingEffectType.Audio);
        game.Play(5);
        var subtitles = game.Engine.SubtitleManager;
        var music = new MusicEffect(game.Engine, 20900, "cd10h68p.raw", false, 100);
        game.Scripts.AddSideFX(music);
        game.Play(10);
        Assert.Contains(">Uh-oh.", subtitles.ShownText);
        Assert.Contains(game.Engine.RenderManager.TextSurface.Data, p => p is not 0 and not RenderManager.TransparentColor);

        // gone with the sound (the game's own announcements may come up meanwhile)
        game.Scripts.KillSideFx(20900);
        game.Play(2);
        Assert.DoesNotContain(subtitles.Subtitles.Values, s => s.Lines.Any(l => l.Text.Contains("Uh-oh.", StringComparison.Ordinal)));
    }

    [Fact]
    public void NemesisMenuDropsDownFromTheTopAndHidesAgain()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.GoTo("mq10");
        var menu = game.Engine.RenderManager.MenuSurface;
        Assert.DoesNotContain(menu.Data, p => p != 0);

        // the trigger is the top two rows; once down, the bar keeps it open
        game.Mouse(InputEventType.MouseMove, (320, 1));
        game.Play(40);
        Assert.True(game.Engine.Menu.InMenu);
        Assert.Equal(2, game.Scripts.GetStateValue(StateKey.MenuState));
        Assert.Contains(menu.Data, p => p != 0);
        game.Mouse(InputEventType.MouseMove, (320, 20));
        game.Play(5);
        Assert.True(game.Engine.Menu.InMenu);

        game.Mouse(InputEventType.MouseMove, (320, 240));
        game.Play(40);
        Assert.False(game.Engine.Menu.InMenu);
        Assert.Equal(0, game.Scripts.GetStateValue(StateKey.MenuState));
        Assert.DoesNotContain(menu.Data, p => p != 0);
    }

    [Fact]
    public void QuittingFromTheMenuAsksFirst()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } path)
        {
            return;
        }

        var game = new Game(path, "zgi");
        game.GoTo("ps10");
        string question = game.Engine.StringManager.GetTextLine(StringManager.ExitPrompt);

        void ClickQuit()
        {
            // Grand Inquisitor's quit button is the fourth, from x 455
            game.Mouse(InputEventType.MouseMove, (500, 5));
            game.Play(30);
            game.Mouse(InputEventType.MouseDown, (500, 5));
            game.Mouse(InputEventType.MouseUp, (500, 5));
            game.Play(3);
        }

        ClickQuit();
        Assert.Equal(question, game.Engine.SubtitleManager.ShownText);
        game.Host.Input.Push(InputEvent.KeyDown(Key.N));
        game.Play(10);
        Assert.False(game.Engine.ShouldQuit);
        Assert.NotEqual(question, game.Engine.SubtitleManager.ShownText);

        ClickQuit();
        game.Host.Input.Push(InputEvent.KeyDown(Key.Y));
        for (int i = 0; i < 10 && !game.Engine.ShouldQuit; i++)
        {
            game.Engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60));
        }

        Assert.True(game.Engine.ShouldQuit);
    }

    [Fact]
    public void NemesisDeathScreenShowsTheTitlersLine()
    {
        if (GameLibrary.Path("zork-nemesis") is not { } path)
        {
            return;
        }

        var game = new Game(path, "znemesis");
        game.GoTo("gjde");
        var titler = Assert.Single(game.Scripts.ActiveControls.OfType<TitlerControl>());
        Assert.True(titler.Strings.Count > 27);

        var before = game.Engine.RenderManager.BackgroundImageSurface.Clone();
        titler.SetString(3);
        Assert.Equal(3, titler.CurrentString);
        Assert.NotEqual(before.Data, game.Engine.RenderManager.BackgroundImageSurface.Data);
    }

    [Fact]
    public void TypedTextComesOutACharacterAtATime()
    {
        if (GameLibrary.Path("ZGI_DVD.iso") is not { } path)
        {
            return;
        }

        var game = new Game(path, "zgi");
        game.GoTo("ps10");
        var tty = new TtyTextEffect(game.Engine, 20901, "help1.str", new ZRect(34, 41, 422, 295), 1);
        game.Scripts.AddSideFX(tty);
        Assert.Equal(1, game.Scripts.GetStateValue(20901));
        Assert.True(tty.Length > 100);

        // a character a cycle, and a style tag in one
        game.Play(20);
        Assert.InRange(tty.Position, 5, tty.Length - 1);
        for (int i = 0; i < 200 && game.Scripts.GetSideFX(20901) is not null; i++)
        {
            game.Play(20);
        }

        Assert.Null(game.Scripts.GetSideFX(20901));
        Assert.Equal(2, game.Scripts.GetStateValue(20901));
    }
}
