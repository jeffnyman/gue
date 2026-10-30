using Gue.Audio.Mt32;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.Made.Detection;

namespace Gue.Made.Tests;

/// <summary>
/// Plays Return to Zork headless along a script of inputs and checks where it gets: a regression
/// test for the whole engine. Skipped without the game data.
/// </summary>
public class WalkthroughTests
{
    /// <summary>The intro, the credits and the first cutscene are over by here (the cutscene ends at 195 s).</summary>
    private const int InPlay = 12200;

    private sealed class Run
    {
        private readonly Dictionary<int, List<InputEvent>> _inputs = [];

        public Run(ISaveStore saves, Mt32RomSet? mt32Roms = null)
        {
            var root = GameLibrary.Folder("return-to-zork")!;
            var (container, games) = new EngineRegistry().Add(new MadeEngineProvider()).DetectInDirectory(root)!.Value;
            Host = new HeadlessHost(saves: saves);
            Engine = new MadeEngine(Host, container, (MadeDetectedGame)games[0])
            {
                KernelTrace = (name, argv) => Calls.Add((name, Engine!.Millis, argv.Count > 0 ? argv[argv.Count - 1] : (short)0)),
                Mt32Roms = mt32Roms,
            };
        }

        public HeadlessHost Host { get; }

        public MadeEngine Engine { get; }

        /// <summary>Every kernel call: its name, when, and its first argument.</summary>
        public List<(string Name, int Millis, short FirstArg)> Calls { get; } = [];

        public Run Key(int tick, Key key, char ascii = default) => At(tick, InputEvent.KeyDown(key, ascii: ascii), InputEvent.KeyUp(key, ascii: ascii));

        /// <summary>Moves to the point, then presses and releases the left button, as a hand would.</summary>
        public Run Click(int tick, int x, int y)
            => At(tick - 2, InputEvent.MouseMove(x, y))
                .At(tick, InputEvent.MouseDown(MouseButton.Left, x, y))
                .At(tick + 6, InputEvent.MouseUp(MouseButton.Left, x, y));

        public Run Type(int tick, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                Key(tick + i * 10, (Key)char.ToLowerInvariant(text[i]), text[i]);
            }

            return this;
        }

        public void Play(int ticks)
        {
            Engine.Initialize();
            for (int tick = 0; tick < ticks; tick++)
            {
                if (_inputs.TryGetValue(tick, out var events))
                {
                    events.ForEach(Host.Input.Push);
                }

                Assert.True(Engine.Tick(tick == 0 ? TimeSpan.Zero : Host.TickInterval).Continue, $"The game stopped at tick {tick}.");
            }
        }

        private Run At(int tick, params InputEvent[] events)
        {
            if (!_inputs.TryGetValue(tick, out var list))
            {
                _inputs[tick] = list = [];
            }

            list.AddRange(events);
            return this;
        }
    }

    private static bool HaveGame => GameLibrary.Folder("return-to-zork") is not null;

    [Fact]
    public void TheOpeningReachesPlayInTheValley()
    {
        if (!HaveGame)
        {
            return;
        }

        var run = new Run(new MemorySaveStore());
        using (run.Engine)
        {
            run.Play(InPlay);

            // the intro movie, then the first cutscene, each played through
            var movies = run.Calls.Where(c => c.Name == "sfPlayMovie").Select(c => c.Millis).ToList();
            Assert.Equal(2, movies.Count);
            Assert.InRange(movies[0], 18_000, 20_000);
            int afterIntro = run.Calls.First(c => c.Millis > movies[0] && c.Name != "sfPlayMovie").Millis;
            Assert.InRange(afterIntro - movies[0], 104_000, 106_000);

            // and the game is waiting on the player
            Assert.Contains(run.Calls, c => c.Name == "sfPollEvent" && c.Millis > InPlay * 1000 / 60 - 1000);
        }
    }

    /// <summary>
    /// With MT-32 ROMs the music goes to the MT-32, which the game is told about, and the first
    /// music, after the intro movie, plays on it.
    /// </summary>
    [Fact]
    public void TheMusicPlaysOnTheMt32()
    {
        if (!HaveGame || GameLibrary.Mt32Roms() is not { } roms)
        {
            return;
        }

        var run = new Run(new MemorySaveStore(), roms);
        using (run.Engine)
        {
            run.Play(7800);
            Assert.Equal(Sound.SynthType.MT32, run.Engine.Script.Functions.Music.SynthType);
            Assert.Contains(run.Calls, c => c.Name == "sfPlayMusic" && c.FirstArg == 114);
            Assert.True(run.Engine.Script.Functions.Music.IsPlaying);
        }
    }

    /// <summary>
    /// F2 opens the save screen; a click on slot 1, a name typed and "save" write rtz.001 in
    /// ScummVM's format. In a new game, F3, slot 1 and "load" read it back.
    /// </summary>
    [Fact]
    public void SavingAndLoadingThroughTheGamesOwnScreens()
    {
        if (!HaveGame)
        {
            return;
        }

        var saves = new MemorySaveStore();

        var save = new Run(saves).Key(InPlay, Core.Input.Key.F2).Click(InPlay + 400, 60, 22).Type(InPlay + 500, "Valley").Click(InPlay + 700, 138, 182);
        using (save.Engine)
        {
            save.Play(InPlay + 1200);
            Assert.Contains(save.Calls, c => c.Name == "sfSaveGame" && c.FirstArg == 1);
            Assert.Equal("Valley", save.Engine.Database.GetSavegameDescription(saves, "rtz.001", 623));
        }

        var load = new Run(saves).Key(InPlay, Core.Input.Key.F3).Click(InPlay + 400, 60, 22).Click(InPlay + 600, 138, 182);
        using (load.Engine)
        {
            load.Play(InPlay + 1400);
            Assert.Contains(load.Calls, c => c.Name == "sfLoadGame" && c.FirstArg == 1);

            // after loading, the game goes on in the valley
            int loadedAt = load.Calls.First(c => c.Name == "sfLoadGame").Millis;
            Assert.Contains(load.Calls, c => c.Name == "sfPollEvent" && c.Millis > loadedAt + 1000);
        }
    }
}
