using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Scripting;
using Gue.ZVision.Scripting.Effects;
using Xunit.Abstractions;

namespace Gue.ZVision.Tests;

/// <summary>The script manager on hand-written scripts, and every script of both games parsed.</summary>
public class ScriptTests(ITestOutputHelper output)
{
    /// <summary>Keeps what the engine logs, so a test can look for the parser's complaints.</summary>
    internal sealed class ListLog : ILog
    {
        public List<string> Lines { get; } = [];

        public void Write(LogLevel level, string category, string message) => Lines.Add($"{level} {category}: {message}");
    }

    /// <summary>A game made of a ZIX index, a universe script and the given location scripts, in an archive.</summary>
    private static ZVisionEngine Game(ZVisionGameId game, ILog? log = null, params (string Name, string Text)[] scripts)
    {
        var zix = "000000\n----------\nDIR: .\nDIR: .\\scripts.zfs\n----------\n1 scripts.zfs\n";
        // an empty file would be an empty archive entry, which a ZFS does not count as a file
        var files = scripts.Select(s => (s.Name, System.Text.Encoding.Latin1.GetBytes(s.Text + "\n# end\n"))).ToArray();
        var tree = new MemoryGameContainer("game")
            .Add("game/inquis.zix", System.Text.Encoding.Latin1.GetBytes(zix))
            .Add("game/nemesis.zix", System.Text.Encoding.Latin1.GetBytes(zix))
            .Add("game/scripts.zfs", ZfsArchiveTests.Build([0, 0, 0, 0], files));
        var description = new ZVisionGameDescription(game == ZVisionGameId.Nemesis ? "znemesis" : "zgi", string.Empty, [], "en", "dos", ZVisionFeatures.None, game);
        var engine = new ZVisionEngine(new HeadlessHost(log), new SubfolderGameContainer(tree, "game"), new ZVisionDetectedGame(description, "test"));
        engine.Initialize();
        return engine;
    }

    private static void Run(ZVisionEngine engine, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            engine.Tick(TimeSpan.FromMilliseconds(1000.0 / 60));
        }
    }

    private const string Universe = """
        puzzle:500 {
            criteria {
                [600] = 1
            }
            results {
                action:assign(601, 7)
                action:add(601, [602])
            }
        }
        """;

    [Fact]
    public void PuzzlesFireOnTheirCriteriaAndSetTheirKeyToOne()
    {
        var engine = Game(ZVisionGameId.Nemesis, null, ("universe.scr", Universe), ("g.scr", ""), ("ga.scr", ""), ("gary.scr", ""));
        var scripts = engine.ScriptManager;
        Run(engine, 2);
        Assert.Equal("gary", scripts.CurrentLocation.ToString());
        Assert.Equal(0, scripts.GetStateValue(601));

        scripts.SetStateValue(602, 3);
        scripts.SetStateValue(600, 1);
        Run(engine, 2);
        Assert.Equal(10, scripts.GetStateValue(601));
        Assert.Equal(1, scripts.GetStateValue(500));

        // done: it does not fire again while its key is 1
        scripts.SetStateValue(601, 0);
        Run(engine, 2);
        Assert.Equal(0, scripts.GetStateValue(601));
    }

    [Fact]
    public void LocationChangesReadTheScriptsOfWhatChanged()
    {
        const string gary = """
            puzzle:10 {
                criteria {
                    [11] > 0
                }
                results {
                    event:change_location(t, a, 20, 1440)
                }
            }
            """;
        const string ta20 = """
            puzzle:20 {
                criteria {
                }
                results {
                    action:set_screen(ta20s11c.tga)
                    action:timer:30(2)
                }
                flags {
                    DO_ME_NOW
                }
            }
            control:40 pana {
                angle(30.5)
                zeropoint(100)
            }
            """;
        var visited = new List<Location>();
        var engine = Game(ZVisionGameId.Nemesis, null, ("universe.scr", ""), ("g.scr", ""), ("ga.scr", ""), ("gary.scr", gary), ("t.scr", ""), ("ta.scr", ""), ("ta20.scr", ta20));
        var scripts = engine.ScriptManager;
        scripts.LocationTrace = visited.Add;

        Run(engine, 1);
        scripts.SetStateValue(11, 1);
        Run(engine, 2);

        Assert.Equal(["gary", "ta20"], visited.Select(l => l.ToString()));
        Assert.Equal(1440u, scripts.CurrentLocation.Offset);
        Assert.Equal((int)'t', scripts.GetStateValue(StateKey.World));
        Assert.Equal((int)'g', scripts.GetStateValue(StateKey.LastWorld));
        Assert.Equal("ta20s11c.tga", engine.RenderManager.BackgroundImage);
        Assert.Equal(Graphics.RenderState.Panorama, engine.RenderManager.RenderTable.State);
        Assert.Equal(100, engine.RenderManager.RenderTable.PanoramaZeroPoint);

        // a Nemesis timer counts seconds: 1 while it runs, 2 when it is done
        Assert.Equal(1, scripts.GetStateValue(30));
        Run(engine, 125);
        Assert.Equal(2, scripts.GetStateValue(30));
        Assert.Empty(scripts.SideEffects);
    }

    [Fact]
    public void InventoryKeepsTheItemInHandFirst()
    {
        var engine = Game(ZVisionGameId.GrandInquisitor, null, ("universe.scr", ""), ("g.scr", ""), ("ga.scr", ""), ("gary.scr", ""));
        var scripts = engine.ScriptManager;

        scripts.InventoryAdd(5);
        scripts.InventoryAdd(8);
        scripts.InventoryAdd(5);
        Assert.Equal(3, scripts.GetStateValue(StateKey.InvCntSlot));
        Assert.Equal([8, 5, 0], [scripts.GetStateValue(101), scripts.GetStateValue(102), scripts.GetStateValue(103)]);
        Assert.Equal(8, scripts.GetStateValue(StateKey.InventoryItem));

        scripts.InventoryCycle();
        Assert.Equal(5, scripts.GetStateValue(StateKey.InventoryItem));
        scripts.InventoryDrop(5);
        Assert.Equal(2, scripts.GetStateValue(StateKey.InvCntSlot));
        Assert.Equal(0, scripts.GetStateValue(StateKey.InventoryItem));
    }

    [Fact]
    public void ActionsParseTheirArgumentsAsScummVMDoes()
    {
        var engine = Game(ZVisionGameId.GrandInquisitor, null, ("universe.scr", ""), ("g.scr", ""), ("ga.scr", ""), ("gary.scr", ""));
        var scripts = engine.ScriptManager;

        // "%c, %c, %c%c, %u": node and view run together
        Assert.Equal(new Location('t', 'a', '2', '0', 1440), new ActionChangeLocation(engine, 11, "t, a, 20, 1440").Location);

        // a slot value in brackets is read when the action runs
        scripts.SetStateValue(700, 42);
        new ActionAssign(engine, 11, "701, [700]").Execute();
        Assert.Equal(42, scripts.GetStateValue(701));

        // the kill action takes a key, or a kind of effect in quotes
        new ActionTimer(engine, 710, "5").Execute();
        new ActionTimer(engine, 711, "5").Execute();
        Assert.Equal(2, scripts.SideEffects.Count);
        new ActionKill(engine, 11, "\"timer\"").Execute();
        Assert.Empty(scripts.SideEffects);

        // killed early, a Grand Inquisitor timer leaves the hundredths it had left
        Assert.Equal(5, scripts.GetStateValue(710));
    }

    [Fact]
    public void AnimationsAndSoundsStandInUntilTheyArePorted()
    {
        var engine = Game(ZVisionGameId.Nemesis, null, ("universe.scr", ""), ("g.scr", ""), ("ga.scr", ""), ("gary.scr", ""));
        var scripts = engine.ScriptManager;

        // the first cycle moves to gary, with the extra passes a location change gets
        Run(engine, 1);

        // an animation whose file is missing: 1 while it plays, 2 when done, then gone
        new ActionPlayAnimation(engine, 800, "anim.rlf 0 0 10 10 0 5 1 0 0 0 15").Execute();
        Run(engine, 1);
        Assert.Equal(1, scripts.GetStateValue(800));
        Run(engine, 1);
        Assert.Equal(2, scripts.GetStateValue(800));
        Assert.Empty(scripts.SideEffects);

        // a sound that cannot be played ends at once
        new ActionMusic(engine, 810, "0 missing.raw 0 100", false).Execute();
        Assert.IsType<MusicEffect>(Assert.Single(scripts.SideEffects));
        Run(engine, 1);
        Assert.Equal(2, scripts.GetStateValue(810));
    }

    [Theory]
    [InlineData("zork-nemesis", "znemesis")]
    [InlineData("ZGI_DVD.iso", "zgi")]
    [InlineData("ZGI_DVD.iso", "znemesis")]
    public void EveryScriptParses(string path, string gameId)
    {
        if (GameLibrary.Path(path) is not { } found)
        {
            return;
        }

        var log = new ListLog();
        var (container, game) = new EngineRegistry().Add(new ZVisionEngineProvider()).DetectAt(found)
            .SelectMany(f => f.Games.Select(g => (f.Container, Game: (ZVisionDetectedGame)g)))
            .Single(f => f.Game.GameId == gameId);
        var engine = new ZVisionEngine(new HeadlessHost(log), container, game);
        engine.Initialize();

        var scriptFiles = engine.Files.EnumerateFiles().Select(f => f.Name).Where(n => n.EndsWith(".scr", StringComparison.OrdinalIgnoreCase)).ToList();
        int puzzles = 0, controls = 0, results = 0;
        foreach (var name in scriptFiles)
        {
            var counts = engine.ScriptManager.ParseForCheck(name);
            puzzles += counts.Puzzles;
            controls += counts.Controls;
            results += counts.Results;
        }

        output.WriteLine($"{gameId}: {scriptFiles.Count} scripts, {puzzles} puzzles, {controls} controls, {results} results");
        var complaints = log.Lines.Where(l => l.Contains("Malformed") || l.Contains("Unhandled")).Distinct().ToList();
        foreach (var line in complaints)
        {
            output.WriteLine(line);
        }

        Assert.Empty(engine.ScriptManager.UnhandledActions);
        Assert.True(puzzles > 1000);

        // the controls' description files and animations are all there
        Assert.DoesNotContain(log.Lines, l => l.Contains("could be opened") || l.Contains("Error opening") || l.Contains("Error loading animation"));
    }
}
