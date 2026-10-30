using Gue.Audio;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.Made.Database;
using Gue.Made.Detection;
using Gue.Made.Graphics;
using Gue.Made.Resources;
using Gue.Made.Script;

namespace Gue.Made;

/// <summary>
/// The MADE interpreter, port of ScummVM's <c>MadeEngine</c> (<c>engines/made/made.cpp</c>) for
/// Return to Zork. The game is one script that runs until the player quits; it runs here as an
/// async task that the engine resumes from <see cref="Tick"/> whenever the wait it is in ends.
/// </summary>
public sealed class MadeEngine : Engine
{
    private const int TimerCount = 50;

    private readonly int[] _timers = new int[TimerCount];
    private readonly Queue<InputEvent> _events = new();
    private Random _random;
    private TimeSpan _engineTime;
    private Task? _gameTask;
    private ClockedSource? _audioClock;
    private bool _quit;

    public MadeEngine(IHost host, IGameContainer game, MadeDetectedGame detected)
        : base(host, game, detected)
    {
        Description = detected.Description;
        _random = host.RandomSeed is { } seed ? new Random(seed) : new Random();
    }

    public MadeGameDescription Description { get; }

    /// <summary>The game database: objects, variables and the script code.</summary>
    public string DatabaseFile { get; private set; } = string.Empty;

    /// <summary>The resource archive: pictures, animations, sounds, fonts, menus and music.</summary>
    public string ResourceFile { get; private set; } = string.Empty;

    public ResourceReader Resources { get; private set; } = null!;

    public GameDatabase Database { get; private set; } = null!;

    public Screen Screen { get; private set; } = null!;

    public ScriptInterpreter Script { get; private set; } = null!;

    /// <summary>Everything the game plays is mixed here, at the host's rate.</summary>
    public Mixer Mixer { get; private set; } = null!;

    /// <summary>Called with every kernel call before it runs; may be set before <see cref="Initialize"/>.</summary>
    public Action<string, ScriptArgs>? KernelTrace { get; init; }

    /// <summary>What the interpreter's waits run on; the engine advances it from <see cref="Tick"/>.</summary>
    public FrameScheduler Scheduler { get; } = new();

    /// <summary>ScummVM's "intro_music_digital" option: the intro with digital sound (true) or with music (false).</summary>
    public bool IntroMusicDigital { get; init; } = true;

    public bool ShouldQuit => _quit;

    /// <summary>Milliseconds of engine time, ScummVM's getMillis.</summary>
    public int Millis => (int)_engineTime.TotalMilliseconds;

    // the event state the scripts read, as handleEvents leaves it
    public int EventNum { get; set; }

    public int EventMouseX { get; private set; }

    public int EventMouseY { get; private set; }

    public int EventKey { get; private set; }

    /// <summary>Where the host's mouse is, which the cursor follows even while the game waits.</summary>
    public (int X, int Y) CursorPosition { get; private set; }

    public int SoundRate { get; set; }

    public int MusicBeatStart { get; set; }

    public int CdTimeStart { get; set; }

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
        Mixer = new Mixer(Host.Audio.SampleRate);
        Database = new GameDatabase(LoadDatabase());
        Screen = new Screen(this);
        Script = new ScriptInterpreter(this, new ScriptFunctions(this) { Trace = KernelTrace });
        Host.Log.Info("made", $"{Detected}: database {DatabaseFile} ({Database.Name}, {Database.ObjectCount} objects), resources {ResourceFile}.");

        Host.Graphics.SetMode(Screen.Width, Screen.Height);
        Host.Graphics.SetTitle($"GUE - {Detected.Title}");
        ResetAllTimers();
        StartAudio();
    }

    /// <summary>
    /// Starts the main script; it runs synchronously up to its first wait. The first
    /// <see cref="Tick"/> calls it; a test may call it sooner, after <see cref="Initialize"/>.
    /// </summary>
    public void Start()
    {
        if (_gameTask is not null)
        {
            return;
        }

        if (Script is null)
        {
            throw new InvalidOperationException("MadeEngine.Start: call Initialize first.");
        }

        using (NoSynchronizationContext.Enter())
        {
            _gameTask = RunGameAsync();
        }
    }

    private void StartAudio()
    {
        // the clock keeps sounds ending on time when the host reads no audio (headless runs, tests)
        _audioClock = new ClockedSource(Mixer, Host.Audio.SampleRate);
        try
        {
            Host.Audio.Start(_audioClock);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Host.Log.Warning("made.sound", $"Audio output unavailable, running silent: {ex.Message}");
        }
    }

    private byte[] LoadDatabase()
    {
        if (!Description.Features.HasFlag(MadeFeatures.CdCompressed))
        {
            return Game.ReadAllBytes(DatabaseFile);
        }

        using var red = Game.Open(DatabaseFile);
        return RedReader.Load(red, "rtzcd.dat") ?? throw new InvalidDataException($"{DatabaseFile} holds no rtzcd.dat.");
    }

    private async Task RunGameAsync()
    {
        short result = await Script.RunScriptAsync(Database.MainCodeObjectIndex);
        Host.Log.Debug("made", $"Main script returned {result}.");
        _quit = true;
    }

    public override TickResult Tick(TimeSpan elapsed)
    {
        using var noContext = NoSynchronizationContext.Enter();
        _engineTime += elapsed;

        bool cursorMoved = false;
        while (Host.Input.TryRead(out var inputEvent))
        {
            if (inputEvent.Type == InputEventType.Quit)
            {
                QuitGame();
                return TickResult.Quit;
            }

            if (inputEvent.Type == InputEventType.MouseMove)
            {
                CursorPosition = (inputEvent.X, inputEvent.Y);
                cursorMoved = true;
            }

            _events.Enqueue(inputEvent);
        }

        Start();
        _audioClock?.Update(_engineTime);
        Scheduler.Advance(_engineTime);

        if (_gameTask is { IsFaulted: true })
        {
            var inner = _gameTask.Exception?.InnerException ?? _gameTask.Exception!;
            throw new InvalidOperationException($"The MADE interpreter failed: {inner.Message}", inner);
        }

        if (_gameTask is null || _gameTask.IsCompleted || _quit)
        {
            return TickResult.Quit;
        }

        // the cursor moves while the game is busy waiting, as ScummVM's does
        if (cursorMoved && Scheduler.IsWaiting)
        {
            Screen.UpdateScreen();
        }

        var delay = (Scheduler.WakeAt ?? _engineTime) - _engineTime;
        return delay > TimeSpan.Zero ? TickResult.After(delay) : TickResult.Immediately;
    }

    public void QuitGame() => _quit = true;

    /// <summary>Takes in the events that came since the last call, as ScummVM's handleEvents. A later event overwrites an earlier one.</summary>
    public void HandleEvents()
    {
        while (_events.TryDequeue(out var e))
        {
            switch (e.Type)
            {
                case InputEventType.MouseMove:
                    EventMouseX = e.X;
                    EventMouseY = e.Y;
                    break;
                case InputEventType.MouseDown when e.Button == MouseButton.Left:
                    EventNum = 2;
                    break;
                case InputEventType.MouseUp when e.Button == MouseButton.Left:
                    EventNum = 1;
                    break;
                case InputEventType.MouseDown when e.Button == MouseButton.Right:
                    EventNum = 4;
                    break;
                case InputEventType.MouseUp when e.Button == MouseButton.Right:
                    EventNum = 3;
                    break;
                case InputEventType.KeyDown:
                    HandleKey(e);
                    break;
            }
        }
    }

    /// <summary>
    /// Takes in every waiting event and says whether Escape was among them, as the movie player's
    /// own event loop: what else came is dropped, as there.
    /// </summary>
    public bool TakeEscape()
    {
        bool escape = false;
        while (_events.TryDequeue(out var e))
        {
            escape |= e.Type == InputEventType.KeyDown && e.Key == Key.Escape;
        }

        return escape;
    }

    /// <summary>The keys ScummVM's keymapper gives: F1 to F4 for the menu, save, load and repeat, and the arrows to move the cursor.</summary>
    private void HandleKey(InputEvent e)
    {
        switch (e.Key)
        {
            case Key.F1 or Key.F2 or Key.F3 or Key.F4:
                EventNum = 5;
                EventKey = 21 + (e.Key - Key.F1);
                break;
            case Key.Up:
                MoveCursor(EventMouseX, Math.Max(0, EventMouseY - 1));
                break;
            case Key.Down:
                MoveCursor(EventMouseX, Math.Min(199, EventMouseY + 1));
                break;
            case Key.Left:
                MoveCursor(Math.Max(0, EventMouseX - 1), EventMouseY);
                break;
            case Key.Right:
                MoveCursor(Math.Min(319, EventMouseX + 1), EventMouseY);
                break;
            case Key.Backspace:
                EventNum = 5;
                EventKey = 9;
                break;
            default:
                EventNum = 5;
                EventKey = e.Ascii;
                break;
        }
    }

    private void MoveCursor(int x, int y)
    {
        EventMouseX = x;
        EventMouseY = y;
        CursorPosition = (x, y);
    }

    // Timers count in 30ths of a second

    private short Ticks => (short)(Millis * 30 / 1000);

    public short GetTimer(short timerNum)
        => timerNum is > 0 and <= TimerCount && _timers[timerNum - 1] != -1 ? (short)(Ticks - _timers[timerNum - 1]) : (short)32000;

    public void SetTimer(short timerNum, short value)
    {
        if (timerNum is > 0 and <= TimerCount)
        {
            _timers[timerNum - 1] = value;
        }
    }

    public void ResetTimer(short timerNum)
    {
        if (timerNum is > 0 and <= TimerCount)
        {
            _timers[timerNum - 1] = Ticks;
        }
    }

    public short AllocTimer()
    {
        for (int i = 0; i < TimerCount; i++)
        {
            if (_timers[i] == -1)
            {
                _timers[i] = Ticks;
                return (short)(i + 1);
            }
        }

        return 0;
    }

    public void FreeTimer(short timerNum)
    {
        if (timerNum is > 0 and <= TimerCount)
        {
            _timers[timerNum - 1] = -1;
        }
    }

    public void ResetAllTimers() => Array.Fill(_timers, -1);

    /// <summary>A number from 0 to <paramref name="max"/> inclusive, ScummVM's getRandomNumber; a negative max wraps as the unsigned original.</summary>
    public int GetRandomNumber(int max) => max >= 0 ? _random.Next(max + 1) : (int)(uint)_random.NextInt64((long)(uint)max + 1);

    /// <summary>Reseeds, unless the host fixed the seed for repeatable runs.</summary>
    public void Randomize()
    {
        if (Host.RandomSeed is null)
        {
            _random = new Random();
        }
    }

    /// <summary>ScummVM names saves after the game's target: rtz.001 and so on.</summary>
    public string SavegameFilename(short saveNum) => $"{Detected.GameId}.{saveNum:D3}";

    public ValueTask UpdateScreenAndWaitAsync(int delay) => Screen.UpdateScreenAndWaitAsync(delay);

    public override void Dispose()
    {
        if (_audioClock is not null)
        {
            Host.Audio.Stop();
        }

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
