using Gue.Audio.Mt32;
using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.Host.Sdl;
using Gue.Made;
using Gue.Made.Script;
using Gue.ZMachine;
using Gue.ZMachine.Detection;
using Gue.ZVision;

namespace Gue.Player;

internal static class Program
{
    private sealed class Options
    {
        public string? GamePath { get; set; }

        /// <summary>Which game to run when the folder or disc holds more than one, by its ID.</summary>
        public string? GameId { get; set; }

        public bool ListOnly { get; set; }

        /// <summary>The window scale, or null for the engine's own: 3 for the graphical games, 1 for a text game's full-size screen.</summary>
        public int? Scale { get; set; }

        /// <summary>Run without a window for this many ticks of 1/60 s.</summary>
        public int? Headless { get; set; }

        /// <summary>Headless: write the last frame here.</summary>
        public string? Screenshot { get; set; }

        /// <summary>Headless: write a frame to this folder every <see cref="ShotEvery"/> ticks.</summary>
        public string? ShotFolder { get; set; }

        public int ShotEvery { get; set; } = 60;

        /// <summary>Headless: write everything the game played to this WAV file.</summary>
        public string? Wav { get; set; }

        /// <summary>Where saves go, instead of the user's GUE save folder.</summary>
        public string? SaveFolder { get; set; }

        /// <summary>Log every kernel call with its arguments.</summary>
        public bool Trace { get; set; }

        /// <summary>Headless: press these keys at these ticks.</summary>
        public List<(int Tick, Key Key, char Ascii)> Keys { get; } = [];

        /// <summary>Headless: click the left button at these ticks.</summary>
        public List<(int Tick, int X, int Y)> Clicks { get; } = [];

        public bool Verbose { get; set; }

        /// <summary>The folder holding the MT-32 or CM-32L ROMs, to play the music on the MT-32.</summary>
        public string? Mt32Roms { get; set; }

        public Mt32Model Mt32Model { get; set; } = Mt32Model.Auto;

        /// <summary>A Z-machine game: type the commands in this file, one a line.</summary>
        public string? Commands { get; set; }

        /// <summary>Headless, a Z-machine game: no screen, and what it printed written here, or to the console with "-".</summary>
        public string? Transcript { get; set; }
    }

    private static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.WriteLine($"gue {Version()}");
            return 0;
        }

        if (args is ["--help"] or ["-h"])
        {
            PrintUsage();
            return 0;
        }

        if (Parse(args) is not { } options)
        {
            PrintUsage();
            return 2;
        }

        // started with no game, as a double-clicked program is: ask for a folder, unless the options
        // are for the console or there is no display to ask on
        bool picking = options.GamePath is null;
        if (picking && (options.ListOnly || options.Headless is not null || !SdlDialogs.Available()))
        {
            PrintUsage();
            return 2;
        }

        var log = new TextWriterLog(Console.Error, options.Verbose || options.Trace ? LogLevel.Debug : LogLevel.Info);
        var registry = new EngineRegistry()
            .Add(new MadeEngineProvider { Log = log })
            .Add(new ZVisionEngineProvider { Log = log })
            .Add(new ZMachineEngineProvider { Log = log });

        options.GamePath ??= PickGame(registry);
        if (options.GamePath is null)
        {
            return 0;
        }

        var found = registry.DetectAt(options.GamePath);
        if (found.Count == 0)
        {
            Console.Error.WriteLine($"No supported game found in {options.GamePath}.");
            return 1;
        }

        if (options.ListOnly)
        {
            foreach (var (folder, games) in found)
            {
                foreach (var game in games)
                {
                    Console.WriteLine($"{game}  in {(folder is DirectoryGameContainer directory ? directory.Path : folder.Name)}");
                }
            }

            return 0;
        }

        // the first game found, or the one asked for: the Grand Inquisitor DVD has Nemesis on it too
        var (container, detected) = found
            .SelectMany(f => f.Games.Select(g => (f.Container, Game: g)))
            .FirstOrDefault(f => options.GameId is null || f.Game.GameId.Equals(options.GameId, StringComparison.OrdinalIgnoreCase));
        if (detected is null)
        {
            Fail(picking, $"No game '{options.GameId}' in {options.GamePath}; --list shows what is there.");
            return 1;
        }

        // the ROMs are found by their contents, whatever the files are called
        Mt32RomSet? mt32Roms = null;
        if (options.Mt32Roms is not null)
        {
            mt32Roms = Directory.Exists(options.Mt32Roms) ? Mt32RomSet.FromDirectory(options.Mt32Roms, options.Mt32Model) : null;
            if (mt32Roms is null)
            {
                Fail(picking, $"No complete pair of MT-32 or CM-32L control and PCM ROMs in {options.Mt32Roms}");
                return 1;
            }

            log.Info("player", $"MT-32 ROMs: {mt32Roms.Description}, {mt32Roms.Pcm.Info.Description}");
        }

        var saveDirectory = options.SaveFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "gue", "saves", detected.GameId);

        if (options.Headless is { } ticks)
        {
            return RunHeadless(registry, container, detected, options, ticks, log, saveDirectory, mt32Roms);
        }

        using var host = new SdlHost(new SdlHostOptions
        {
            Title = $"GUE - {detected.Title}",
            Icon = IconFor(detected),
            Scale = options.Scale ?? (detected is ZMachineDetectedGame ? 1 : 3),
            Log = log,
            Saves = new FileSaveStore(saveDirectory),
        });
        using var engine = Create(registry, host, container, detected, options, log, mt32Roms);
        host.Run(engine);
        return 0;
    }

    /// <summary>
    /// Asks for a game folder until one has a game in it or the player gives up: the folder, or
    /// null. The dialog opens where the last game was found.
    /// </summary>
    private static string? PickGame(EngineRegistry registry)
    {
        var remembered = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "gue", "last-folder.txt");
        string? last = null;
        try
        {
            last = File.Exists(remembered) ? File.ReadAllText(remembered).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        try
        {
            while (SdlDialogs.PickFolder(last) is { } folder)
            {
                last = folder;
                if (registry.DetectAt(folder).Count > 0)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(remembered)!);
                        File.WriteAllText(remembered, folder);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }

                    return folder;
                }

                if (!SdlDialogs.Ask(
                    "GUE",
                    $"No Return to Zork, Zork Nemesis, Grand Inquisitor or Infocom game was found in {folder} or its subfolders.",
                    "Choose another folder",
                    "Quit"))
                {
                    break;
                }
            }

            return null;
        }
        finally
        {
            SdlDialogs.Close();
        }
    }

    /// <summary>Reports an error on the console, and in a message box when the game was picked, as a double-clicked player's console goes unread.</summary>
    private static void Fail(bool picking, string message)
    {
        Console.Error.WriteLine(message);
        if (picking)
        {
            SdlDialogs.ShowError("GUE", message);
        }
    }

    /// <summary>
    /// The game's icon, carried in the player, named by the first part of the game's ID: every
    /// release of Zork I has zork1's, and its InvisiClues too. Null for a game without one.
    /// </summary>
    internal static WindowIcon? IconFor(DetectedGame game)
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream($"icons/{game.GameId.Split('-')[0]}.ico");
        if (stream is null)
        {
            return null;
        }

        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return WindowIcon.Read(bytes.ToArray());
    }

    private static Engine Create(EngineRegistry registry, IHost host, IGameContainer container, DetectedGame detected, Options options, ILog log, Mt32RomSet? mt32Roms)
    {
        if (detected is Gue.ZVision.Detection.ZVisionDetectedGame zvision)
        {
            // --trace logs every puzzle that fires; the locations reached are logged at debug level
            return new ZVisionEngine(host, container, zvision)
            {
                PuzzleTrace = options.Trace ? puzzle => log.Debug("trace", $"puzzle {puzzle.Key}: {string.Join("; ", puzzle.ResultActions)}") : null,
                LocationTrace = location => log.Debug("zvision", $"location {location}"),
            };
        }

        if (detected is ZMachineDetectedGame story)
        {
            // a transcript is the text alone, as Rezrov's --run writes it
            var zmachine = new ZMachineEngine(host, container, story) { TextOnly = options.Transcript is not null };
            if (options.Commands is not null)
            {
                foreach (var command in File.ReadLines(options.Commands))
                {
                    zmachine.Type(command);
                }
            }

            return zmachine;
        }

        if (detected is not Gue.Made.Detection.MadeDetectedGame)
        {
            return registry.Create(host, container, detected);
        }

        MadeEngine? made = null;
        made = new MadeEngine(host, container, (Gue.Made.Detection.MadeDetectedGame)detected)
        {
            KernelTrace = KernelTrace(options, log, () => made!.Millis),
            Mt32Roms = mt32Roms,
        };
        return made;
    }

    private static int RunHeadless(EngineRegistry registry, IGameContainer container, DetectedGame detected, Options options, int ticks, ILog log, string saveDirectory, Mt32RomSet? mt32Roms)
    {
        var host = new HeadlessHost(log, new FileSaveStore(saveDirectory));
        using var engine = Create(registry, host, container, detected, options, log, mt32Roms);
        engine.Initialize();

        if (options.ShotFolder is not null)
        {
            Directory.CreateDirectory(options.ShotFolder);
        }

        // headless, the recorder reads the mix in step with the ticks, as a sound card would
        var recording = new List<short>();
        double framesOwed = 0;
        var chunk = new short[8192];

        int tick = 0;
        for (; tick < ticks; tick++)
        {
            foreach (var (at, key, ascii) in options.Keys)
            {
                if (tick == at)
                {
                    host.Input.Push(InputEvent.KeyDown(key, ascii: ascii));
                    host.Input.Push(InputEvent.KeyUp(key, ascii: ascii));
                }
            }

            foreach (var (at, x, y) in options.Clicks)
            {
                // move, press, and release a few ticks later, as a hand would
                if (tick == at - 2)
                {
                    host.Input.Push(InputEvent.MouseMove(x, y));
                }
                else if (tick == at)
                {
                    host.Input.Push(InputEvent.MouseDown(MouseButton.Left, x, y));
                }
                else if (tick == at + 6)
                {
                    host.Input.Push(InputEvent.MouseUp(MouseButton.Left, x, y));
                }
            }

            if (!engine.Tick(tick == 0 ? TimeSpan.Zero : host.TickInterval).Continue)
            {
                break;
            }

            if (options.Wav is not null && host.Audio.Source is { } source)
            {
                framesOwed += host.TickInterval.TotalSeconds * host.Audio.SampleRate;
                while (framesOwed >= 1)
                {
                    int frames = (int)Math.Min(framesOwed, chunk.Length / 2);
                    source.Read(chunk.AsSpan(0, frames * 2));
                    recording.AddRange(chunk.AsSpan(0, frames * 2));
                    framesOwed -= frames;
                }
            }

            if (options.ShotFolder is not null && tick % options.ShotEvery == 0 && (host.Graphics.LastFrame ?? (object?)host.Graphics.LastTrueColorFrame) is not null)
            {
                File.WriteAllBytes(Path.Combine(options.ShotFolder, $"{tick:D6}.png"), host.Graphics.EncodePng());
            }
        }

        log.Info("player", engine is MadeEngine made ? $"Stopped after {tick} ticks, {made.Script.OpcodeCount} opcodes." : $"Stopped after {tick} ticks.");
        if (options.Transcript is not null && engine is ZMachineEngine zmachine)
        {
            if (options.Transcript == "-")
            {
                Console.Write(zmachine.Transcript);
            }
            else
            {
                File.WriteAllText(options.Transcript, zmachine.Transcript);
            }
        }

        if (options.Wav is not null)
        {
            File.WriteAllBytes(options.Wav, Gue.Audio.WavWriter.Encode(recording.ToArray(), host.Audio.SampleRate, 2));
        }

        if (options.Screenshot is not null && (host.Graphics.LastFrame ?? (object?)host.Graphics.LastTrueColorFrame) is not null)
        {
            File.WriteAllBytes(options.Screenshot, host.Graphics.EncodePng());
        }

        return 0;
    }

    /// <summary>The engine options the command line sets, before the host initialises the engine.</summary>
    private static Action<string, ScriptArgs>? KernelTrace(Options options, ILog log, Func<int> millis)
    {
        if (!options.Trace)
        {
            return null;
        }

        return (name, argv) =>
        {
            var values = new short[argv.Count];
            for (int i = 0; i < argv.Count; i++)
            {
                values[i] = argv[argv.Count - 1 - i];
            }

            log.Debug("trace", $"{millis(),8} {name}({string.Join(", ", values)})");
        };
    }

    private static Options? Parse(string[] args)
    {
        var options = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;

            switch (arg)
            {
                case "--game" when Next() is { } id:
                    options.GameId = id;
                    break;
                case "--list":
                    options.ListOnly = true;
                    break;
                case "--scale" when int.TryParse(Next(), out var scale) && scale > 0:
                    options.Scale = scale;
                    break;
                case "--headless" when int.TryParse(Next(), out var ticks) && ticks > 0:
                    options.Headless = ticks;
                    break;
                case "--screenshot" when Next() is { } path:
                    options.Screenshot = path;
                    break;
                case "--shots" when Next() is { } folder:
                    options.ShotFolder = folder;
                    break;
                case "--shot-every" when int.TryParse(Next(), out var every) && every > 0:
                    options.ShotEvery = every;
                    break;
                case "--click" when Next() is { } spec:
                    // tick:x,y;tick:x,y
                    foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var pieces = part.Split(':', ',');
                        if (pieces.Length != 3 || !int.TryParse(pieces[0], out var t) || !int.TryParse(pieces[1], out var x) || !int.TryParse(pieces[2], out var y))
                        {
                            return null;
                        }

                        options.Clicks.Add((t, x, y));
                    }

                    break;
                case "--wav" when Next() is { } wav:
                    options.Wav = wav;
                    break;
                case "--key" when Next() is { } keys:
                    // tick:name;tick:name, a Key name (F2, Escape, Return) or a single character
                    foreach (var part in keys.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var pieces = part.Split(':', 2);
                        if (pieces.Length != 2 || !int.TryParse(pieces[0], out var at))
                        {
                            return null;
                        }

                        if (pieces[1].Length == 1)
                        {
                            char c = pieces[1][0];
                            options.Keys.Add((at, (Key)char.ToLowerInvariant(c), c));
                        }
                        else if (Enum.TryParse<Key>(pieces[1], ignoreCase: true, out var key))
                        {
                            options.Keys.Add((at, key, key is Key.Return or Key.Escape or Key.Backspace ? (char)key : '\0'));
                        }
                        else
                        {
                            return null;
                        }
                    }

                    break;
                case "--saves" when Next() is { } saves:
                    options.SaveFolder = saves;
                    break;
                case "--trace":
                    options.Trace = true;
                    break;
                case "--mt32-roms" when Next() is { } roms:
                    options.Mt32Roms = roms;
                    break;
                case "--mt32-model" when Next() is { } model:
                    switch (model.ToLowerInvariant())
                    {
                        case "cm32l" or "cm-32l" or "lapc":
                            options.Mt32Model = Mt32Model.Cm32l;
                            break;
                        case "mt32" or "mt-32":
                            options.Mt32Model = Mt32Model.Mt32;
                            break;
                        case "auto":
                            options.Mt32Model = Mt32Model.Auto;
                            break;
                        default:
                            Console.Error.WriteLine($"Unknown MT-32 model '{model}'. Use cm32l, mt32 or auto.");
                            return null;
                    }

                    break;
                case "--commands" when Next() is { } commands:
                    options.Commands = commands;
                    break;
                case "--transcript" when Next() is { } transcript:
                    options.Transcript = transcript;
                    break;
                case "-v" or "--verbose":
                    options.Verbose = true;
                    break;
                default:
                    if (arg.StartsWith('-') || options.GamePath is not null)
                    {
                        Console.Error.WriteLine($"Unknown or incomplete argument: {arg}");
                        return null;
                    }

                    options.GamePath = arg;
                    break;
            }
        }

        // no path at all is allowed: the player then asks for a folder
        return options.GamePath is null || Directory.Exists(options.GamePath) || File.Exists(options.GamePath) ? options : null;
    }

    /// <summary>The player's version, as its package is numbered: <c>0.2.0-alpha</c>, without the commit the build adds after a plus.</summary>
    private static string Version()
    {
        string version = typeof(Program).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
        int plus = version.IndexOf('+');
        return plus < 0 ? version : version[..plus];
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("""
            usage: gue <game folder, .iso or Z-code story file> [options]
                   gue --version
              with no game, asks for a folder in the system's folder dialog
              --list                  show the games found and stop
              --game ID               run this game when there are several (rtz, znemesis, zgi, zork1-r88)
              --scale N               window scale (default 3, or 1 for a Z-machine game)
              --headless TICKS        run without a window for TICKS ticks of 1/60 s
              --screenshot FILE       headless: write the last frame to FILE
              --shots FOLDER          headless: write a frame every --shot-every ticks (default 60)
              --click T:X,Y;...       headless: click the left button at tick T
              --key T:KEY;...         headless: press KEY (F2, Escape, Return, or a character) at tick T
              --wav FILE              headless: record the game's audio to FILE
              --commands FILE         a Z-machine game: type the commands in FILE, one a line
              --transcript FILE       headless, a Z-machine game: no screen, its text to FILE (- for the console)
              --saves FOLDER          keep saves in FOLDER (default: the user's GUE save folder)
              --mt32-roms FOLDER      play the music on the MT-32 emulator with the ROMs in FOLDER
              --mt32-model NAME       cm32l or mt32 when FOLDER has both (default: CM-32L, as ScummVM)
              --trace                 log every kernel call
              -v, --verbose           debug logging
            """);
    }
}
