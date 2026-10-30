using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Host.Sdl;
using Gue.Made;

namespace Gue.Player;

internal static class Program
{
    private static int Main(string[] args)
    {
        string? gamePath = null;
        bool listOnly = false;
        int scale = 3;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--list":
                    listOnly = true;
                    break;
                case "--scale" when i + 1 < args.Length && int.TryParse(args[i + 1], out var value) && value > 0:
                    scale = value;
                    i++;
                    break;
                case "-h" or "--help":
                    PrintUsage();
                    return 0;
                default:
                    if (args[i].StartsWith('-') || gamePath is not null)
                    {
                        Console.Error.WriteLine($"Unknown argument: {args[i]}");
                        PrintUsage();
                        return 2;
                    }

                    gamePath = args[i];
                    break;
            }
        }

        if (gamePath is null || !Directory.Exists(gamePath))
        {
            PrintUsage();
            return 2;
        }

        var log = new TextWriterLog(Console.Error);
        var registry = new EngineRegistry().Add(new MadeEngineProvider { Log = log });

        if (registry.DetectInDirectory(gamePath) is not var (container, games))
        {
            Console.Error.WriteLine($"No supported game found in {gamePath}.");
            return 1;
        }

        if (listOnly)
        {
            foreach (var game in games)
            {
                Console.WriteLine($"{game}  in {container.Path}");
            }

            return 0;
        }

        var detected = games[0];
        var saveDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "gue", "saves", detected.GameId);
        using var host = new SdlHost(new SdlHostOptions
        {
            Title = $"GUE - {detected.Title}",
            Scale = scale,
            Log = log,
            Saves = new FileSaveStore(saveDirectory),
        });
        using var engine = registry.Create(host, container, detected);
        engine.Initialize();
        host.Run(engine);
        return 0;
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("usage: gue <game folder> [--list] [--scale N]");
    }
}
