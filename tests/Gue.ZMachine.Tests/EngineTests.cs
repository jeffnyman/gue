using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZMachine.Detection;

namespace Gue.ZMachine.Tests;

/// <summary>
/// The engine GUE runs a story in: detection of the stories in <c>_gue/_zcode</c>, the
/// interpreter on its own thread handing control back at each prompt, and the transcript that
/// comes out. Skipped without the stories.
/// </summary>
public class EngineTests
{
    private static (DirectoryGameContainer Container, IReadOnlyList<DetectedGame> Games)? Stories()
    {
        var first = Corpus.StoryFiles().FirstOrDefault();
        return first is null ? null : new EngineRegistry().Add(new ZMachineEngineProvider()).DetectInDirectory(Path.GetDirectoryName(first)!, maxDepth: 0);
    }

    private static ZMachineEngine? Start(string gameId, HeadlessHost host)
    {
        if (Stories() is not var (container, games))
        {
            return null;
        }

        var engine = (ZMachineEngine)new ZMachineEngineProvider().Create(host, container, games.Single(g => g.GameId == gameId));
        engine.Initialize();
        return engine;
    }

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

    [Fact]
    public void EveryStoryRunsToItsFirstPrompt()
    {
        if (Stories() is not var (container, games))
        {
            return;
        }

        var problems = new List<string>();
        foreach (var game in games)
        {
            using var engine = (ZMachineEngine)new ZMachineEngineProvider().Create(new HeadlessHost(), container, game);
            engine.Initialize();
            var result = engine.Tick(TimeSpan.Zero);

            // the first tick runs the game until it asks for a command or a key, and no further
            if (!result.Continue || engine.Waiting is not (InterpreterWait.Line or InterpreterWait.Key) || engine.Transcript.Length == 0)
            {
                problems.Add($"{game.GameId}: {engine.Waiting}, {engine.Failure?.Message ?? "no error"}, {engine.Transcript.Length} characters");
            }
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void ZorkOnesOpeningIsTheTranscriptRezrovGives()
    {
        // the oracle is rezrov --run --seed 1 with the commands piped in, recorded beside the test
        using var engine = Start("zork1-r88", new HeadlessHost());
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
    public void ACommandTypedOnTheKeyboardIsEnteredWithReturn()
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
        Assert.Equal("open mailbox", engine.Typing);
        Assert.DoesNotContain("leaflet", engine.Transcript);

        host.Input.PushKey(Key.Return, ascii: '\r');
        engine.Tick(TimeSpan.Zero);
        Assert.Equal("", engine.Typing);
        Assert.EndsWith(">open mailbox\nOpening the small mailbox reveals a leaflet.\n\n>", engine.Transcript);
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
    }

    [Fact]
    public void DisposingAnEngineWaitingForInputEndsItsThread()
    {
        var engine = Start("zork1-r88", new HeadlessHost());
        if (engine is null)
        {
            return;
        }

        engine.Tick(TimeSpan.Zero);
        Assert.Equal(InterpreterWait.Line, engine.Waiting);
        Assert.True(engine.ThreadIsAlive);

        // the interpreter is unwound from inside its read, rather than left blocked for good
        engine.Dispose();
        Assert.False(engine.ThreadIsAlive);
    }
}
