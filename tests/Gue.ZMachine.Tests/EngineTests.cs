using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZMachine.Detection;

namespace Gue.ZMachine.Tests;

/// <summary>
/// The engine GUE runs a story in: detection of the stories in <c>_gue/_zcode</c>, the
/// interpreter on its own thread handing control back whenever it waits for the player, the
/// screen it is drawn on, and the transcript that comes out without one. Skipped without the
/// stories.
/// </summary>
public class EngineTests
{
    private static (DirectoryGameContainer Container, IReadOnlyList<DetectedGame> Games)? Stories()
    {
        var first = Corpus.StoryFiles().FirstOrDefault();
        return first is null ? null : new EngineRegistry().Add(new ZMachineEngineProvider()).DetectInDirectory(Path.GetDirectoryName(first)!, maxDepth: 0);
    }

    private static ZMachineEngine? Start(string gameId, HeadlessHost host, bool textOnly = false)
    {
        if (Stories() is not var (container, games))
        {
            return null;
        }

        var engine = new ZMachineEngine(host, container, (ZMachineDetectedGame)games.Single(g => g.GameId == gameId)) { TextOnly = textOnly };
        engine.Initialize();
        return engine;
    }

    // what the screen shows, as one string
    private static string Shown(ZMachineEngine engine) => string.Join("\n", engine.ScreenText());

    [Fact]
    public void EveryStoryIsDetectedByItsHeader()
    {
        if (Stories() is not var (_, games))
        {
            return;
        }

        // named from the catalog of Infocom's games, told apart by release; the two with
        // pictures carry the Blorb beside them
        Assert.Equal(
            [
                "beyondzork-r57", "enchanter-r29", "sorcerer-r15", "spellbreaker-r87", "wishbringer-r23",
                "wishbringer-r69", "zorkzero-r393", "zork1-r52", "zork1-r15", "zork1-r2", "zork1-r88",
                "zork2-r48", "zork3-r17", "ztuu-r16",
            ],
            games.Select(g => g.GameId));
        var stories = games.Cast<ZMachineDetectedGame>().ToList();
        Assert.Equal(["beyondzork-r57", "zorkzero-r393"], stories.Where(g => g.BlorbFile is not null).Select(g => g.GameId));
        Assert.Equal(ZMachineVersion.V1, stories.Single(g => g.GameId == "zork1-r2").Version);
        Assert.Equal("Zork: The Undiscovered Underground", stories.Single(g => g.GameId == "ztuu-r16").Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryStoryRunsToItsFirstPrompt(bool textOnly)
    {
        if (Stories() is not var (container, games))
        {
            return;
        }

        var problems = new List<string>();
        foreach (var game in games)
        {
            using var engine = new ZMachineEngine(new HeadlessHost(), container, (ZMachineDetectedGame)game) { TextOnly = textOnly };
            engine.Initialize();
            var result = engine.Tick(TimeSpan.Zero);

            // the first tick runs the game until it waits for the player, and no further
            bool waiting = engine.Waiting is InterpreterWait.Line or InterpreterWait.Key or InterpreterWait.Keys;
            bool shown = textOnly ? engine.Transcript.Length > 0 : engine.ScreenText().Any(row => row.Length > 0);
            if (!result.Continue || !waiting || !shown)
            {
                problems.Add($"{game.GameId}: {engine.Waiting}, {engine.Failure?.Message ?? "no error"}");
            }
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void ZorkOnesOpeningIsTheTranscriptRezrovGives()
    {
        // the oracle is rezrov --run --seed 1 with the commands piped in, recorded beside the test
        using var engine = Start("zork1-r88", new HeadlessHost(), textOnly: true);
        if (engine is null)
        {
            return;
        }

        var oracle = Path.Combine(AppContext.BaseDirectory, "Oracle", "zork1-r88-opening");
        foreach (var command in File.ReadLines(oracle + ".commands"))
        {
            engine.Type(command);
        }

        Assert.True(engine.Tick(TimeSpan.Zero).Continue);
        Assert.Equal(InterpreterWait.Line, engine.Waiting);
        Assert.Equal(File.ReadAllText(oracle + ".transcript"), engine.Transcript);
    }

    [Fact]
    public void ZorkOnesOpeningPlaysOnTheScreenPastEachScreenful()
    {
        // the same commands typed on the screen: more than a screenful of text, so the [MORE]s
        // in the way are dismissed as a player would, and the game ends where the oracle does
        using var engine = Start("zork1-r88", new HeadlessHost());
        if (engine is null)
        {
            return;
        }

        foreach (var command in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Oracle", "zork1-r88-opening.commands")))
        {
            engine.Type(command);
        }

        engine.Tick(TimeSpan.Zero);
        var rows = engine.ScreenText();
        Assert.Matches(@"^ East of Chasm +Score: 35 +Moves: 15$", rows[0]);
        Assert.Contains("Your score is 35 (total of 350 points), in 15 moves.", rows);
        Assert.Equal(">", rows[^1]);
        Assert.False(engine.Screen!.IsShowingMore);
    }

    [Fact]
    public void ACommandTypedOnTheKeyboardIsEditedOnTheScreenAndEnteredWithReturn()
    {
        var host = new HeadlessHost();
        using var engine = Start("zork1-r88", host);
        if (engine is null)
        {
            return;
        }

        engine.Tick(TimeSpan.Zero);
        foreach (var c in "opeb")
        {
            host.Input.PushKey((Key)c, ascii: c);
        }

        host.Input.PushKey(Key.Backspace, ascii: '\b');
        foreach (var c in "n mailbox")
        {
            host.Input.PushKey((Key)c, ascii: c);
        }

        engine.Tick(TimeSpan.Zero);
        Assert.Equal(">open mailbox", engine.ScreenText()[^1]);
        Assert.DoesNotContain("leaflet", Shown(engine));

        host.Input.PushKey(Key.Return, ascii: '\r');
        engine.Tick(TimeSpan.Zero);
        Assert.Equal(["Opening the small mailbox reveals a leaflet.", "", ">"], engine.ScreenText().TakeLast(3));
    }

    [Fact]
    public void AGameSavedAtItsOwnPromptIsAQuetzalFileThatRestores()
    {
        var host = new HeadlessHost();
        using var engine = Start("zork1-r88", host);
        if (engine is null)
        {
            return;
        }

        // the name is asked in the game's window, with the last one used offered: return takes it
        foreach (var command in new[] { "open mailbox", "take leaflet", "save", "", "drop leaflet" })
        {
            engine.Type(command);
        }

        engine.Tick(TimeSpan.Zero);
        Assert.Contains("Save the game as: save", engine.ScreenText());
        Assert.Contains("Dropped.", engine.ScreenText());
        Assert.Equal(["zork1-r88-save.sav"], host.Saves.List("zork1-r88-"));
        using (var saved = host.Saves.OpenRead("zork1-r88-save.sav")!)
        {
            var form = new byte[12];
            saved.ReadExactly(form);
            Assert.Equal("FORM", System.Text.Encoding.ASCII.GetString(form, 0, 4));
            Assert.Equal("IFZS", System.Text.Encoding.ASCII.GetString(form, 8, 4));
        }

        // the restore lists what there is, and the leaflet dropped after the save is held again
        engine.Type("restore");
        engine.Type("");
        engine.Type("inventory");
        engine.Tick(TimeSpan.Zero);
        var rows = engine.ScreenText();
        Assert.Contains("Saved: save", rows);
        Assert.Equal(["You are carrying:", "  A leaflet", "", ">"], rows.TakeLast(4));
    }

    [Fact]
    public void TheScreenIsPaintedInTheWindow()
    {
        var host = new HeadlessHost();
        using var engine = Start("zork1-r88", host);
        if (engine is null)
        {
            return;
        }

        engine.Tick(TimeSpan.Zero);

        // 80 by 25 cells of Liberation Mono, with a margin round them
        var frame = host.Graphics.LastTrueColorFrame!;
        Assert.Equal((892, 562), (frame.Width, frame.Height));
        Assert.Equal((892, 562), (host.Graphics.Width, host.Graphics.Height));

        // the status line is reverse video, light behind dark letters; below it the page is black
        // with light letters on it, at the foot of the screen, where a version 3 game begins
        Assert.Equal(0xDCDCDCu, frame[ScreenPainter.Padding + 1, ScreenPainter.Padding + 1]);
        Assert.Equal(0u, frame[0, 0]);
        var page = frame.Pixels.AsSpan(frame.Width * (frame.Height - 100), frame.Width * 90).ToArray();
        Assert.Contains(page, p => p == 0xDCDCDCu);

        // nothing changed, nothing presented again
        int presented = host.Graphics.TrueColorPresentCount;
        engine.Tick(TimeSpan.FromSeconds(1.0 / 60));
        Assert.Equal(presented, host.Graphics.TrueColorPresentCount);
    }

    [Fact]
    public void QuittingEndsTheEngineAndTheThread()
    {
        using var engine = Start("zork1-r88", new HeadlessHost());
        if (engine is null)
        {
            return;
        }

        engine.Type("quit");
        engine.Type("y");
        Assert.False(engine.Tick(TimeSpan.Zero).Continue);
        Assert.Equal(InterpreterWait.Ended, engine.Waiting);
        Assert.Null(engine.Failure);
        Assert.True(engine.Interpreter.HasQuit);
        Assert.False(engine.ThreadIsAlive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisposingAnEngineWaitingForInputEndsItsThread(bool textOnly)
    {
        var engine = Start("zork1-r88", new HeadlessHost(), textOnly);
        if (engine is null)
        {
            return;
        }

        engine.Tick(TimeSpan.Zero);
        Assert.Equal(textOnly ? InterpreterWait.Line : InterpreterWait.Keys, engine.Waiting);
        Assert.True(engine.ThreadIsAlive);

        // the interpreter is unwound from inside its read, rather than left blocked for good
        engine.Dispose();
        Assert.False(engine.ThreadIsAlive);
    }
}
