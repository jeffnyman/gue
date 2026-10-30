using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.Made.Detection;
using Gue.Made.Resources;

namespace Gue.Made;

/// <summary>
/// The MADE interpreter, port of ScummVM's <c>engines/made/made.cpp</c>. So far it opens the
/// resource archive; the script interpreter and screen follow (see ROADMAP.md, stages M2 and M3).
/// </summary>
public sealed class MadeEngine : Engine
{
    public MadeEngine(IHost host, IGameContainer game, MadeDetectedGame detected)
        : base(host, game, detected)
    {
        Description = detected.Description;
    }

    public MadeGameDescription Description { get; }

    /// <summary>The game database: objects, variables and the script code.</summary>
    public string DatabaseFile { get; private set; } = string.Empty;

    /// <summary>The resource archive: pictures, animations, sounds, fonts, menus and music.</summary>
    public string ResourceFile { get; private set; } = string.Empty;

    public ResourceReader Resources { get; private set; } = null!;

    public override void Initialize()
    {
        (DatabaseFile, ResourceFile) = DataFiles(Description.Features);
        foreach (var name in new[] { DatabaseFile, ResourceFile })
        {
            if (!Game.Exists(name))
            {
                throw new FileNotFoundException($"{Detected.Title}: {name} is missing.", name);
            }
        }

        Resources = new ResourceReader(Game.Open(ResourceFile));
        Host.Log.Info("made", $"{Detected}: database {DatabaseFile}, resources {ResourceFile}.");
    }

    public override TickResult Tick(TimeSpan elapsed)
    {
        Host.Log.Warning("made", "The MADE interpreter is not implemented yet.");
        return TickResult.Quit;
    }

    public override void Dispose()
    {
        Resources?.Dispose();
        base.Dispose();
    }

    /// <summary>The files <c>MadeEngine::run</c> opens for Return to Zork. A compressed CD reads its database out of rtzcd.red.</summary>
    public static (string Database, string Resources) DataFiles(MadeFeatures features) => features switch
    {
        _ when features.HasFlag(MadeFeatures.Demo) => ("demo.dat", "demo.prj"),
        _ when features.HasFlag(MadeFeatures.Cd) => ("rtzcd.dat", "rtzcd.prj"),
        _ when features.HasFlag(MadeFeatures.CdCompressed) => ("rtzcd.red", "rtzcd.prj"),
        _ when features.HasFlag(MadeFeatures.Floppy) => ("rtz.dat", "rtz.prj"),
        _ => throw new NotSupportedException($"Unknown Return to Zork features {features}."),
    };
}
