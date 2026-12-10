using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZMachine.Detection;
using Gue.ZMachine.Execution;
using Gue.ZMachine.Screen;

namespace Gue.ZMachine.Tests;

/// <summary>
/// The engine GUE runs a story in: detection of the stories in <c>_gue/_zcode</c>, the
/// interpreter on its own thread handing control back whenever it waits for the player, the
/// screen it is drawn on, and the transcript that comes out without one. Skipped without the
/// stories.
/// </summary>
public class EngineTests
{
    /// <summary>
    /// The registry finds a story by its file as well as by its folder: given the file, the one
    /// story it is, by its <see cref="DetectedGame.GameFile"/>; given the folder, every story there.
    /// </summary>
    [Fact]
    public void DetectAtFindsAStoryByItsFile()
    {
        if (Corpus.StoryFile("zork1-r88-s840726.z3") is not { } story)
        {
            return;
        }

        var registry = new EngineRegistry().Add(new ZMachineEngineProvider());
        var found = Assert.Single(registry.DetectAt(story));
        var game = Assert.Single(found.Games);
        Assert.Equal("zork1-r88-s840726.z3", game.GameFile);
        Assert.Equal("zork1-r88", game.GameId);

        var inFolder = Assert.Single(registry.DetectAt(Path.GetDirectoryName(story)!));
        Assert.True(inFolder.Games.Count > 1);
        Assert.Contains(inFolder.Games, g => g.GameFile == "zork1-r88-s840726.z3");

        // a file of the folder that is no story is no game
        string other = Directory.GetFiles(Path.GetDirectoryName(story)!).First(f => !Corpus.StoryFiles().Contains(f));
        Assert.Empty(registry.DetectAt(other));
    }

    // every story, each detected in its own folder, as the player finds it; empty without them
    private static List<(DirectoryGameContainer Container, ZMachineDetectedGame Game)> Stories()
    {
        var registry = new EngineRegistry().Add(new ZMachineEngineProvider());
        return [.. Corpus.StoryFiles()
            .Select(f => Path.GetDirectoryName(f)!)
            .Distinct()
            .Select(folder => registry.DetectInDirectory(folder, maxDepth: 0))
            .OfType<(DirectoryGameContainer Container, IReadOnlyList<DetectedGame> Games)>()
            .SelectMany(f => f.Games.Select(g => (f.Container, (ZMachineDetectedGame)g)))];
    }

    private static ZMachineEngine? Start(string gameId, HeadlessHost host, bool textOnly = false)
    {
        if (Stories() is not { Count: > 0 } stories)
        {
            return null;
        }

        var (container, game) = stories.Single(s => s.Game.GameId == gameId);
        var engine = new ZMachineEngine(host, container, game) { TextOnly = textOnly };
        engine.Initialize();
        return engine;
    }

    // what the screen shows, as one string
    private static string Shown(ZMachineEngine engine) => string.Join("\n", engine.ScreenText());

    [Fact]
    public void EveryStoryIsDetectedByItsHeader()
    {
        var stories = Stories().Select(s => s.Game).ToList();
        if (stories.Count == 0)
        {
            return;
        }

        // named from the catalog of Infocom's games, told apart by release, and by the file's
        // name where two have the same; the InvisiClues are stories of their own, a game's
        // hints as menus; the two with pictures carry the Blorb beside them
        Assert.Equal(
            [
                "beyondzork-invisiclues-r1", "beyondzork-r57",
                "enchanter-invisiclues-r1", "enchanter-r29",
                "sorcerer-invisiclues-r1", "sorcerer-r15", "sorcerer-r18-original", "sorcerer-r18-patched",
                "spellbreaker-invisiclues-r1", "spellbreaker-r87-patched", "spellbreaker-r87",
                "wishbringer-r23", "wishbringer-invisiclues-r1", "wishbringer-r69",
                "zorkzero-invisiclues-r1", "zorkzero-r393",
                "zork1-r52", "zork1-invisiclues-r1", "zork1-r88",
                "zork2-invisiclues-r1", "zork2-r48",
                "zork3-invisiclues-r1", "zork3-r17",
                "ztuu-invisiclues-r1", "ztuu-r16",
            ],
            stories.Select(g => g.GameId));
        Assert.Equal(["beyondzork-r57", "zorkzero-r393"], stories.Where(g => g.BlorbFile is not null).Select(g => g.GameId));
        Assert.Equal("Sorcerer (patched)", stories.Single(g => g.GameId == "sorcerer-r18-patched").Title);
        Assert.Equal("Zork I InvisiClues", stories.Single(g => g.GameId == "zork1-invisiclues-r1").Title);
        Assert.Equal("Zork: The Undiscovered Underground", stories.Single(g => g.GameId == "ztuu-r16").Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryStoryRunsToItsFirstPrompt(bool textOnly)
    {
        var problems = new List<string>();
        foreach (var (container, game) in Stories())
        {
            using var engine = new ZMachineEngine(new HeadlessHost(), container, game) { TextOnly = textOnly };
            engine.Initialize();
            var result = engine.Tick(TimeSpan.Zero);

            // the first tick runs the game until it waits for the player, and no further
            bool waiting = engine.Waiting is InterpreterWait.Line or InterpreterWait.Key or InterpreterWait.Keys;
            bool shown = textOnly ? engine.Transcript.Length > 0 : engine.IsShowingTitle || engine.ScreenText().Any(row => row.Length > 0);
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
        Assert.False(engine.IsShowingMore);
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
    public void BeyondZorksTitleScreenIsShownUntilAKey()
    {
        var host = new HeadlessHost();
        using var engine = Start("beyondzork-r57", host);
        if (engine is null)
        {
            return;
        }

        // the Blorb's picture 1, 320 by 200, over black as large as the window lets it go:
        // the full width, with a band above and below
        engine.Tick(TimeSpan.Zero);
        Assert.True(engine.IsShowingTitle);
        var frame = host.Graphics.LastTrueColorFrame!;
        Assert.Equal(0u, frame[frame.Width / 2, 0]);
        Assert.NotEqual(0u, frame[frame.Width / 2, frame.Height / 2]);
        Assert.All(engine.ScreenText(), row => Assert.Empty(row));

        // a script's command waits behind it, the title taken down as a player would
        engine.Type("begin");
        engine.Tick(TimeSpan.Zero);
        Assert.False(engine.IsShowingTitle);
        Assert.Contains("\"Our doom is sealed.\"", engine.ScreenText());
    }

    // Beyond Zork begun, through its prologue, title text, character setup and first key
    private static ZMachineEngine? BeyondZork(HeadlessHost host)
    {
        var engine = Start("beyondzork-r57", host);
        if (engine is not null)
        {
            foreach (var command in new[] { "begin", "", "", "", "" })
            {
                engine.Type(command);
            }

            engine.Tick(TimeSpan.Zero);
        }

        return engine;
    }

    [Fact]
    public void BeyondZorkDrawsItsFrameAndMapInCharacterGraphics()
    {
        var host = new HeadlessHost();
        using var engine = BeyondZork(host);
        if (engine is null)
        {
            return;
        }

        // [zm 16] the box the room is described in and the map beside it are font 3: here the
        // map's room boxes, Hilltop's filled
        var screen = engine.Screen!;
        Assert.Matches(@"^:\s+Hilltop\s+9", engine.ScreenText()[0]);
        Assert.Equal(TextAttributes.CharacterGraphicsFont, screen[1, 0].Attributes.Font);
        Assert.Equal("D8A", engine.ScreenText()[4][^3..]);
        Assert.Equal(TextAttributes.CharacterGraphicsFont, screen[4, 70].Attributes.Font);

        // drawn from the standard's shapes: the filled room is solid in the middle of its cell,
        // and the frame's top edge a line across the width of its cells
        var painter = new ScreenPainter();
        var frame = host.Graphics.LastTrueColorFrame!;
        int Left(int column) => ScreenPainter.Padding + (column * painter.CellWidth);
        int Top(int row) => ScreenPainter.Padding + (row * painter.CellHeight);
        Assert.Equal(0xDCDCDCu, frame[Left(70) + (painter.CellWidth / 2), Top(4) + (painter.CellHeight / 2)]);
        Assert.Contains(Enumerable.Range(Top(1), painter.CellHeight), y => frame[Left(20), y] == 0xDCDCDCu && frame[Left(20) + painter.CellWidth - 1, y] == 0xDCDCDCu);
    }

    [Fact]
    public void AClickOnBeyondZorksMapWalksThere()
    {
        var host = new HeadlessHost();
        using var engine = BeyondZork(host);
        if (engine is null)
        {
            return;
        }

        // [zm 10.3] the room up and to the left of Hilltop, clicked: the game types the way
        var painter = new ScreenPainter();
        int x = ScreenPainter.Padding + (69 * painter.CellWidth) + 2, y = ScreenPainter.Padding + (3 * painter.CellHeight) + 2;
        host.Input.Push(InputEvent.MouseDown(MouseButton.Left, x, y));
        host.Input.Push(InputEvent.MouseUp(MouseButton.Left, x, y));
        engine.Tick(TimeSpan.FromSeconds(1));
        var rows = engine.ScreenText();
        Assert.Contains(">NORTHWEST", rows);
        Assert.Matches(@"^:\s+Edge of Storms\s+9", rows[0]);
    }

    [Fact]
    public void TheColorsAGameChoosesArePaintedAndTypingIsEchoedInThem()
    {
        var host = new HeadlessHost();
        using var engine = BeyondZork(host);
        if (engine is null)
        {
            return;
        }

        // Beyond Zork's second palette is white on blue
        engine.Type("color");
        engine.Type("color");
        engine.Type("inventory");
        engine.Tick(TimeSpan.Zero);
        var rows = engine.ScreenText();
        int typed = rows.ToList().IndexOf(">inventory");
        Assert.Contains("[Color pallette 2 of 6.]", rows);
        Assert.Equal(ScreenColor.Blue, engine.Screen![typed, 5].Attributes.Background);
        var painter = new ScreenPainter();
        Assert.Equal(0x4169E1u, host.Graphics.LastTrueColorFrame![ScreenPainter.Padding + (5 * painter.CellWidth), ScreenPainter.Padding + (typed * painter.CellHeight) + 1]);
    }

    [Fact]
    public void ZorkZeroDrawsItsScreenFromTheBlorbAndPausesAtItsMargin()
    {
        var host = new HeadlessHost();
        using var engine = Start("zorkzero-r393", host);
        if (engine is null)
        {
            return;
        }

        // [zm 8.8] the banner, the compass rose, the pillars, the illuminated capital and the
        // room's picture, all placed in pixels; the banner's text over its picture
        engine.Tick(TimeSpan.Zero);
        var screen = engine.Screen!;
        Assert.Equal((11, 22), (screen.FontWidth, screen.FontHeight));
        Assert.True(screen.Pictures.Count >= 5, $"{screen.Pictures.Count} pictures");
        var rows = engine.ScreenText();
        Assert.Matches(@"^\s+Banquet Hall\s+Flatheadia$", rows[1]);

        // [zm 8.8.3.2.6] a screenful in, [MORE] on the line the scroll cleared, where the text's
        // lines begin rather than at the screen's edge
        Assert.True(engine.IsShowingMore);
        int margin = rows.First(row => row.TrimStart().StartsWith("Banquet Hall", StringComparison.Ordinal) && !row.Contains("Flatheadia")).IndexOf('B');
        Assert.Equal(margin, rows[^1].IndexOf("[MORE]", StringComparison.Ordinal));

        // the pillar's picture is painted in the margin of the frame, where no text is
        var frame = host.Graphics.LastTrueColorFrame!;
        uint pillar = frame[ScreenPainter.Padding + 40, 300];
        Assert.NotEqual(0u, pillar);
        Assert.NotEqual(0xDCDCDCu, pillar);
    }

    [Fact]
    public void AClickOnZorkZerosCompassRoseWalksThere()
    {
        var host = new HeadlessHost();
        using var engine = Start("zorkzero-r393", host);
        if (engine is null)
        {
            return;
        }

        // the rose's E, clicked in pixels at the prompt
        engine.Type("");
        engine.Tick(TimeSpan.Zero);
        host.Input.Push(InputEvent.MouseDown(MouseButton.Left, 476, 57));
        host.Input.Push(InputEvent.MouseUp(MouseButton.Left, 476, 57));
        engine.Tick(TimeSpan.FromSeconds(1));
        var rows = engine.ScreenText();
        Assert.Contains(">east", rows.Select(row => row.Trim()));
        Assert.Matches(@"^\s+Kitchen\s+Flatheadia$", rows[1]);
    }

    [Fact]
    public void ZorkZeroSavesAtItsPromptAndRestores()
    {
        var host = new HeadlessHost();
        using var engine = Start("zorkzero-r393", host);
        if (engine is null)
        {
            return;
        }

        // the question goes in the game's window at its margin, the banner left where it was
        foreach (var command in new[] { "", "save", "" })
        {
            engine.Type(command);
        }

        engine.Tick(TimeSpan.Zero);
        var rows = engine.ScreenText();
        Assert.Contains("Save the game as: save", rows.Select(row => row.Trim()));
        Assert.Matches(@"^\s+Banquet Hall\s+Flatheadia$", rows[1]);
        Assert.Equal(["zorkzero-r393-save.sav"], host.Saves.List("zorkzero-r393-"));

        engine.Type("east");
        engine.Type("restore");
        engine.Type("");
        engine.Tick(TimeSpan.Zero);
        rows = engine.ScreenText();
        Assert.Contains("Okay, restored.", rows.Select(row => row.Trim()));
        Assert.Matches(@"^\s+Banquet Hall\s+Flatheadia$", rows[1]);
    }

    [Fact]
    public void ZorkZerosHintsOpenInTheirOwnWindows()
    {
        using var engine = Start("zorkzero-r393", new HeadlessHost());
        if (engine is null)
        {
            return;
        }

        foreach (var command in new[] { "", "hint", "y" })
        {
            engine.Type(command);
        }

        engine.Tick(TimeSpan.Zero);
        var rows = engine.ScreenText();
        Assert.Equal("InvisiClues (tm)", rows[0].Trim());
        Assert.Contains(rows, row => row.Trim().StartsWith("PROLOGUE", StringComparison.Ordinal));
        Assert.Null(engine.Failure);
    }

    [Fact]
    public void QuittingEndsTheEngine()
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
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEngineWaitsForInputBetweenTicksWithoutAThread(bool textOnly)
    {
        var engine = Start("zork1-r88", new HeadlessHost(), textOnly);
        if (engine is null)
        {
            return;
        }

        // the read is an await on the engine's scheduler, so the interpreter is picked up by the
        // next tick on the thread that ticks it, and nothing is left running when it is disposed
        int thread = Environment.CurrentManagedThreadId;
        int? readOn = null;
        engine.Interpreter.Watcher = new ThreadWatcher(() => readOn = Environment.CurrentManagedThreadId);
        engine.Tick(TimeSpan.Zero);
        Assert.Equal(textOnly ? InterpreterWait.Line : InterpreterWait.Keys, engine.Waiting);

        engine.Type("look");
        engine.Tick(TimeSpan.FromSeconds(1.0 / 60));
        Assert.Equal(thread, readOn);
        Assert.Equal(textOnly ? InterpreterWait.Line : InterpreterWait.Keys, engine.Waiting);
        engine.Dispose();
    }

    /// <summary>Notes when the game has read a command.</summary>
    private sealed class ThreadWatcher(Action typed) : ITurnWatcher
    {
        public void Standing(int room, string name)
        {
        }

        public void Typed(string command) => typed();
    }
}
