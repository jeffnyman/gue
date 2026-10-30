using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;

namespace Gue.ZVision;

/// <summary>
/// The Z-Vision engine, port of ScummVM's <c>ZVision</c> (<c>engines/zvision/zvision.cpp</c>).
/// So far it finds the game's files (stage Z0) and runs its scripts (Z1), on an empty 640x480
/// screen: the renderer, controls, sound and video come with the later stages.
/// </summary>
public sealed class ZVisionEngine : Engine
{
    /// <summary>ScummVM's working window and screen size for both games.</summary>
    public const int ScreenWidth = 640;
    public const int ScreenHeight = 480;

    private readonly Random _random;
    private Surface8? _screen;
    private double _pendingMillis;
    private bool _quit;

    public ZVisionEngine(IHost host, IGameContainer game, ZVisionDetectedGame detected)
        : base(host, game, detected)
    {
        Description = detected.Description;
        _random = host.RandomSeed is { } seed ? new Random(seed) : new Random();
    }

    public ZVisionGameDescription Description { get; }

    public ZVisionGameId GameId => Description.Game;

    public ILog Log => Host.Log;

    /// <summary>The game's files, through its index and archives.</summary>
    public GameFiles Files { get; private set; } = null!;

    public ScriptManager ScriptManager { get; private set; } = null!;

    public RenderManager RenderManager { get; } = new();

    /// <summary>Whether the scripts want the cursor shown (the cursor action).</summary>
    public bool MouseVisible { get; set; } = true;

    /// <summary>The menu bar's enabled menus, as menu_bar_enable sets them.</summary>
    public ushort MenuBarEnabled { get; set; } = 0xFFFF;

    /// <summary>Frames the renderer is to hold off for, as delay_render and location changes ask.</summary>
    public uint RenderDelay { get; private set; }

    /// <summary>The videos the scripts played, which are passed over until stage Z5.</summary>
    public List<string> VideosPassedOver { get; } = [];

    /// <summary>Called with each puzzle that fires; may be set before <see cref="Initialize"/>.</summary>
    public Action<Puzzle>? PuzzleTrace { get; init; }

    /// <summary>Called with each location reached; may be set before <see cref="Initialize"/>.</summary>
    public Action<Location>? LocationTrace { get; init; }

    public bool ShouldQuit => _quit;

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

        // ZVision::initialize: the scripts start, then the settings go into the state table
        ScriptManager = new ScriptManager(this) { PuzzleTrace = PuzzleTrace, LocationTrace = LocationTrace };
        ScriptManager.Initialize();
        LoadSettings();
    }

    public override TickResult Tick(TimeSpan elapsed)
    {
        if (_quit)
        {
            return TickResult.Quit;
        }

        // ZVision::run's loop: the clock, then the scripts
        _pendingMillis += elapsed.TotalMilliseconds;
        uint deltaTime = (uint)_pendingMillis;
        _pendingMillis -= deltaTime;
        ScriptManager.Process(deltaTime);

        if (RenderDelay > 0)
        {
            RenderDelay--;
        }

        Host.Graphics.Present(_screen!);
        return _quit ? TickResult.Quit : TickResult.Immediately;
    }

    /// <summary>getRandomNumber: 0 to <paramref name="max"/>, both included.</summary>
    public int GetRandomNumber(int max) => (int)(uint)_random.NextInt64((uint)max + 1L);

    public void SetRenderDelay(uint frames) => RenderDelay = frames;

    public void Quit() => _quit = true;

    /// <summary>
    /// loadSettings: the settings the scripts read, ScummVM's settingsKeys with their defaults
    /// (GUE has no settings of its own yet), and how scopes run their puzzles.
    /// </summary>
    public void LoadSettings()
    {
        foreach (var (key, value) in Settings)
        {
            ScriptManager.SetStateValue(key, value);
        }

        ScriptManager.SetStateValue(StateKey.ExecScopeStyle, GameId == ZVisionGameId.Nemesis ? 1 : 0);
    }

    /// <summary>saveSettings: GUE keeps no settings yet, so nothing is written.</summary>
    public void SaveSettings()
    {
    }

    // ZVision's settingsKeys and the values ScummVM starts them with
    private static readonly (uint Key, int Value)[] Settings =
    [
        (StateKey.CountryCode, 0),
        (StateKey.VideoLineSkip, 0),
        (StateKey.InstallLevel, 0),
        (StateKey.DebugCheats, 1),
        (StateKey.Cpu, 1),
        (StateKey.Win958, 0),
        (StateKey.Platform, 0),
        (StateKey.Qsound, 1),
        (StateKey.KbdRotateSpeed, 5),
        (StateKey.RotateSpeed, 540),
        (StateKey.NoTurnAnim, 0),
        (StateKey.HighQuality, 1),
        (StateKey.VenusEnable, 1),
        (StateKey.Subtitles, 1),

        // the DVD's MPEG-2 movies: 2 hides the option, as ScummVM built without libmpeg2 does
        (StateKey.MpegMovies, 2),
    ];
}
