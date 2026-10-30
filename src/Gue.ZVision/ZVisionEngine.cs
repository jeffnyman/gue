using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;

namespace Gue.ZVision;

/// <summary>
/// The Z-Vision engine, port of ScummVM's <c>ZVision</c> (<c>engines/zvision/zvision.cpp</c>).
/// So far it finds the game's files (stage Z0) and shows an empty 640x480 screen.
/// </summary>
public sealed class ZVisionEngine : Engine
{
    /// <summary>ScummVM's working window and screen size for both games.</summary>
    public const int ScreenWidth = 640;
    public const int ScreenHeight = 480;

    private Surface8? _screen;

    public ZVisionEngine(IHost host, IGameContainer game, ZVisionDetectedGame detected)
        : base(host, game, detected)
    {
        Description = detected.Description;
    }

    public ZVisionGameDescription Description { get; }

    /// <summary>The game's files, through its index and archives.</summary>
    public GameFiles Files { get; private set; } = null!;

    public override void Initialize()
    {
        Files = GameFiles.Open(Game, Description.Game, Host.Log);
        Host.Log.Info("zvision", $"{Detected}: {Files.ZixFile}, {Files.Folders.Count()} folders, {Files.Archives.Count()} archives, {Files.EnumerateFiles().Count()} files.");
        if (Files.MissingFiles.Count > 0)
        {
            Host.Log.Warning("zvision", $"{Files.MissingFiles.Count} files the index lists are missing, first {Files.MissingFiles[0]}.");
        }

        Host.Graphics.SetMode(ScreenWidth, ScreenHeight);
        Host.Graphics.SetTitle($"GUE - {Detected.Title}");
        _screen = new Surface8(ScreenWidth, ScreenHeight);
    }

    public override TickResult Tick(TimeSpan elapsed)
    {
        Host.Graphics.Present(_screen!);
        return TickResult.After(TimeSpan.FromMilliseconds(100));
    }
}
