using Gue.Audio;
using Gue.Audio.Midi;
using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZVision.Detection;
using Gue.ZVision.Files;
using Gue.ZVision.Graphics;
using Gue.ZVision.Scripting;
using Gue.ZVision.Sound;
using Gue.ZVision.Text;
using Gue.ZVision.Video;

namespace Gue.ZVision;

/// <summary>
/// The Z-Vision engine, port of ScummVM's <c>ZVision</c> (<c>engines/zvision/zvision.cpp</c> and
/// <c>core/events.cpp</c>). The game loop runs as an async task the engine resumes from
/// <see cref="Tick"/>, so that what blocks in ScummVM (turning to a view, playing a video) can
/// wait on frames here: the game's files, its scripts, the screen with the panorama and tilt
/// views, the cursors and turning with the mouse and arrow keys, the controls, the sound, the
/// RLF and AVI animations and videos, the text and subtitles, the menus, and saves.
/// </summary>
internal sealed class ZVisionEngine : Engine
{
    /// <summary>ScummVM's working window and screen size for both games.</summary>
    public const int ScreenWidth = 640;
    public const int ScreenHeight = 480;

    // how close to the working window's edges the mouse turns the view
    private const int RotationScreenEdgeOffset = 60;
    private const int MaxRotationSpeed = 400;

    // ScummVM limits the game to 30 frames a second, but defers to the display's vsync when it is
    // on, as it usually is: 60 frames, with the turning speed halved to keep it the same
    private const int FramesPerSecond = 60;
    private const int KeyBufferSize = 20;

    private readonly Random _random;
    private readonly Queue<InputEvent> _events = new();
    private readonly byte[] _cheatBuffer = new byte[KeyBufferSize];
    private Surface32? _frame;
    private ClockedSource? _audioClock;
    private AudioChannel? _cheatSound;
    private Task? _gameTask;
    private TimeSpan _engineTime;
    private TimeSpan _clockLast;
    private TimeSpan _clockPausedAt;
    private bool _clockPaused;
    private TimeSpan _lastFrameStart;
    private TimeSpan _playTimeBase;
    private TimeSpan _playTimeStart;
    private TimeSpan _fpsStart;
    private int _renderedFrameCount;
    private int _fps;
    private int _frameRenderDelay;
    private int _mouseVelocity;
    private int _keyboardVelocity;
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

    public RenderManager RenderManager { get; private set; } = null!;

    public CursorManager CursorManager { get; private set; } = null!;

    /// <summary>The engine's mix, which the host reads; ScummVM's mixer.</summary>
    public Mixer Mixer { get; private set; } = null!;

    public VolumeManager VolumeManager { get; private set; } = null!;

    public MidiManager MidiManager { get; private set; } = null!;

    public MenuManager Menu { get; private set; } = null!;

    public SubtitleManager SubtitleManager { get; private set; } = null!;

    public StringManager StringManager { get; } = new();

    public TextRenderer TextRenderer { get; private set; } = null!;

    /// <summary>The TrueType fonts the text has loaded.</summary>
    public FontCache Fonts { get; private set; } = null!;

    public SaveManager SaveManager { get; private set; } = null!;

    /// <summary>
    /// Whether the game's keys (turning, Ctrl+S and the like) act; off while an input control
    /// takes typing, when those keys reach the controls as they are.
    /// </summary>
    public bool GameKeymapEnabled { get; set; } = true;

    /// <summary>getTotalPlayTime: the time played, from the start or the save restored.</summary>
    public TimeSpan TotalPlayTime
    {
        get => _playTimeBase + (Scheduler.Now - _playTimeStart);
        set
        {
            _playTimeBase = value;
            _playTimeStart = Scheduler.Now;
        }
    }

    /// <summary>What the game loop's waits run on; the engine advances it from <see cref="Tick"/>.</summary>
    public FrameScheduler Scheduler { get; } = new();

    /// <summary>The menu bar's enabled menus, as menu_bar_enable sets them.</summary>
    public ushort MenuBarEnabled
    {
        get => Menu.MenuBarFlag;
        set => Menu.SetEnable(value);
    }

    /// <summary>A video is playing (ScummVM's _videoIsPlaying): the game loop waits for it.</summary>
    public bool VideoIsPlaying { get; private set; }

    /// <summary>The videos the scripts played, in order.</summary>
    public List<string> VideosPlayed { get; } = [];

    /// <summary>Called with each puzzle that fires; may be set before <see cref="Initialize"/>.</summary>
    public Action<Puzzle>? PuzzleTrace { get; init; }

    /// <summary>Called with each location reached; may be set before <see cref="Initialize"/>.</summary>
    public Action<Location>? LocationTrace { get; init; }

    /// <summary>Where the host's mouse is, in screen coordinates.</summary>
    public (int X, int Y) MousePosition { get; private set; } = (ScreenWidth / 2, ScreenHeight / 2);

    public bool ShouldQuit => _quit;

    /// <summary>g_system->getMillis: the engine's time, which the videos play by.</summary>
    public uint Millis => (uint)Scheduler.Now.TotalMilliseconds;

    public int MouseVelocity => _mouseVelocity;

    public int KeyboardVelocity => _keyboardVelocity;

    /// <summary>Whether the scripts want the cursor shown (the cursor action).</summary>
    public bool MouseVisible
    {
        get => CursorManager.Visible;
        set => CursorManager.ShowMouse(value);
    }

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
        _frame = new Surface32(ScreenWidth, ScreenHeight);

        // ZVision::initialize: the managers, the scripts, then the settings into the state table
        var layout = GameId == ZVisionGameId.Nemesis ? ScreenLayout.Nemesis : ScreenLayout.GrandInquisitor;
        RenderManager = new RenderManager(this, layout);
        Menu = GameId == ZVisionGameId.Nemesis ? new MenuNemesis(this, RenderManager.MenuArea) : new MenuZgi(this, RenderManager.MenuArea);
        SubtitleManager = new SubtitleManager(this, layout);
        SaveManager = new SaveManager(this);
        TextRenderer = new TextRenderer(this);
        Fonts = new FontCache(this);
        CursorManager = new CursorManager(Files, GameId);
        Mixer = new Mixer(Host.Audio.SampleRate);
        VolumeManager = new VolumeManager(GameId == ZVisionGameId.Nemesis ? VolumeScaling.PowerLaw : VolumeScaling.LogAmplitude);

        // ScummVM's default device for the MIDI notes, with no MIDI device set up, is its AdLib driver
        var adLib = new AdLibMidiPlayer(Host.Audio.SampleRate);
        Mixer.Add(adLib);
        MidiManager = new MidiManager(adLib.Send);
        ScriptManager = new ScriptManager(this) { PuzzleTrace = PuzzleTrace, LocationTrace = LocationTrace };
        ScriptManager.Initialize();
        StringManager.Initialize(this);
        LoadSettings();
        StartAudio();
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
            Host.Log.Warning("zvision.sound", $"Audio output unavailable, running silent: {ex.Message}");
        }
    }

    public override void Dispose()
    {
        if (_audioClock is not null)
        {
            Host.Audio.Stop();
        }

        base.Dispose();
    }

    /// <summary>Starts the game loop; the first <see cref="Tick"/> calls it, a test may call it sooner.</summary>
    public void Start()
    {
        if (_gameTask is not null)
        {
            return;
        }

        if (ScriptManager is null)
        {
            throw new InvalidOperationException("ZVisionEngine.Start: call Initialize first.");
        }

        using (NoSynchronizationContext.Enter())
        {
            _gameTask = RunAsync();
        }
    }

    public override TickResult Tick(TimeSpan elapsed)
    {
        using var noContext = NoSynchronizationContext.Enter();
        _engineTime += elapsed;
        while (Host.Input.TryRead(out var inputEvent))
        {
            if (inputEvent.Type == InputEventType.Quit)
            {
                _quit = true;
                return TickResult.Quit;
            }

            if (inputEvent.Type is InputEventType.MouseMove or InputEventType.MouseDown or InputEventType.MouseUp)
            {
                MousePosition = (inputEvent.X, inputEvent.Y);
            }

            _events.Enqueue(inputEvent);
        }

        Start();
        _audioClock?.Update(_engineTime);
        Scheduler.Advance(_engineTime);
        if (_gameTask is { IsFaulted: true })
        {
            var inner = _gameTask.Exception?.InnerException ?? _gameTask.Exception!;
            throw new InvalidOperationException($"The Z-Vision engine failed: {inner.Message}", inner);
        }

        if (_gameTask is null || _gameTask.IsCompleted || _quit)
        {
            return TickResult.Quit;
        }

        // the cursor follows the mouse even while the game waits
        PresentScreen();
        var delay = (Scheduler.WakeAt ?? _engineTime) - _engineTime;
        return delay > TimeSpan.Zero ? TickResult.After(delay) : TickResult.Immediately;
    }

    /// <summary>
    /// playVideo (<c>video/video.cpp</c>): a video shown in the working window until it ends, is
    /// skipped (Space, when it may be) or the game quits, its frames scaled when the rectangle
    /// given is not their size. The game's clock stands still meanwhile, and the screen is shown
    /// every pass so the video does not skip; the wait between passes is half the time to the
    /// next frame. The video is closed at the end.
    /// </summary>
    public async ValueTask PlayVideoAsync(VideoDecoder vid, ZRect dstRect, bool skippable, ushort sub, ZRect srcRect)
    {
        var frameArea = ZRect.FromSize(vid.Width, vid.Height);
        var workingArea = RenderManager.WorkingArea;
        var localWorkingArea = workingArea.MoveTo(0, 0);
        dstRect = (dstRect.IsEmpty ? frameArea : dstRect).Clip(localWorkingArea);
        srcRect = srcRect.IsEmpty ? frameArea : srcRect.Clip(frameArea);

        // getVidSurface: the part of the screen the video is drawn on
        var outRect = dstRect.Translate(workingArea.Left, workingArea.Top).Clip(ZRect.FromSize(ScreenWidth, ScreenHeight));
        dstRect = dstRect.MoveTo(0, 0).Clip(outRect.Width, outRect.Height);
        bool scaled = srcRect.Width != dstRect.Width || srcRect.Height != dstRect.Height;
        bool showSubs = ScriptManager.GetStateValue(StateKey.Subtitles) == 1;

        StopClock();
        vid.Start();
        VideoIsPlaying = true;
        while (!_quit && !vid.EndOfVideo && vid.IsPlaying)
        {
            // the cutscene keymap: Space skips, Ctrl+Q quits; nothing else reaches the game
            while (_events.TryDequeue(out var e))
            {
                if (e.Type == InputEventType.KeyDown && e.Key == Key.Space && skippable)
                {
                    vid.Stop();
                }
                else if (e.Type == InputEventType.KeyDown && e.Key == Key.Q && (e.Modifiers & KeyModifiers.Ctrl) != 0)
                {
                    Quit();
                    vid.Stop();
                }
            }

            if (vid.NeedsUpdate)
            {
                var frame = vid.DecodeNextFrame();
                if (showSubs && sub > 0)
                {
                    SubtitleManager.Update(vid.CurFrame, sub);
                }

                // ScummVM also redraws the part of the text area over the working window, which
                // neither game's layout has
                if (frame is not null)
                {
                    if (!outRect.IsEmpty)
                    {
                        var outSurface = RenderManager.Screen.SubArea(outRect);
                        if (scaled)
                        {
                            RenderManager.ScaleBlit(frame, srcRect, outSurface, dstRect);
                        }
                        else
                        {
                            RenderManager.BlitSurfaceToSurface(frame, srcRect, outSurface, dstRect.Left, dstRect.Top);
                        }
                    }

                    SubtitleManager.Process(0);
                }
            }

            // the screen is shown every pass, so the mouse is drawn and the video does not skip
            RenderManager.RenderSceneToScreen(overlayOnly: true);
            PresentScreen();
            uint wait = vid.TimeToNextFrame / 2;
            if (wait > 0)
            {
                await Scheduler.Delay(TimeSpan.FromMilliseconds(wait));
            }
            else
            {
                await Scheduler.Yield();
            }
        }

        vid.Close();
        VideoIsPlaying = false;
        StartClock();
    }

    /// <summary>getRandomNumber: 0 to <paramref name="max"/>, both included.</summary>
    public int GetRandomNumber(int max) => (int)(uint)_random.NextInt64((uint)max + 1L);

    /// <summary>
    /// loadAnimation: an RLF or AVI animation (<c>video/video.cpp</c>). Where ScummVM stops with an
    /// error (an unknown kind, a missing or unreadable file), GUE logs a warning and gives an
    /// animation with no frames, which ends as soon as it starts.
    /// </summary>
    public VideoDecoder LoadAnimation(string fileName)
    {
        string name = fileName.ToLowerInvariant();
        var stream = Files.OpenFile(fileName, allowSrc: true);
        bool opened = stream is not null;
        if (stream is not null && name.EndsWith(".rlf", StringComparison.Ordinal))
        {
            using (stream)
            {
                var data = new byte[stream.Length];
                stream.ReadExactly(data);
                var rlf = new RlfDecoder(() => Millis);
                if (rlf.Load(data))
                {
                    return rlf;
                }
            }
        }
        else if (stream is not null && name.EndsWith(".avi", StringComparison.Ordinal))
        {
            // the decoder reads the file as it plays and closes it with itself
            var avi = new AviDecoder(() => Millis, Mixer, Log);
            if (avi.Load(stream))
            {
                return avi;
            }
        }
        else
        {
            stream?.Dispose();
        }

        Log.Warning("zvision.video", !opened ? $"Error opening {fileName}" : $"Error loading animation {fileName}");
        return new VideoDecoder(() => Millis);
    }

    /// <summary>setRenderDelay: the next frames are not shown, for scenes that need a moment to settle.</summary>
    public void SetRenderDelay(uint frames) => _frameRenderDelay = (int)frames;

    public bool CanRender => _frameRenderDelay <= 0;

    public void Quit() => _quit = true;

    /// <summary>quit: with <paramref name="askFirst"/>, only when the player says yes to the game's question.</summary>
    public async ValueTask<bool> QuitAsync(bool askFirst)
    {
        if (askFirst && !await SubtitleManager.AskQuestionAsync(StringManager.GetTextLine(StringManager.ExitPrompt), safeDefault: true))
        {
            return false;
        }

        Quit();
        return true;
    }

    /// <summary>The next input event, for the loops that wait on the player (the game's questions).</summary>
    public bool TryDequeueEvent(out InputEvent e) => _events.TryDequeue(out e);

    /// <summary>The keymap's quit action, Ctrl+Q.</summary>
    public static bool IsQuitKey(InputEvent e) => e.Type == InputEventType.KeyDown && e.Key == Key.Q && (e.Modifiers & KeyModifiers.Ctrl) != 0;

    /// <summary>The frames shown in the last second, as the FRAME cheat and F10 show them.</summary>
    public int Fps => _fps;

    /// <summary>Clock::stop: the time the scripts see stands still (while turning to a view or playing a video).</summary>
    public void StopClock()
    {
        if (!_clockPaused)
        {
            _clockPausedAt = Scheduler.Now;
            _clockPaused = true;
        }
    }

    public void StartClock()
    {
        if (_clockPaused)
        {
            _clockLast = Scheduler.Now;
            _clockPaused = false;
        }
    }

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

    /// <summary>The panorama quality and turning settings put back after a Nemesis save is restored, which has no settings of its own for them.</summary>
    public void ApplyDisplaySettings()
    {
        foreach (var (key, value) in Settings)
        {
            if (key is StateKey.HighQuality or StateKey.NoTurnAnim)
            {
                ScriptManager.SetStateValue(key, value);
            }
        }
    }

    /// <summary>saveSettings: GUE keeps no settings yet, so nothing is written.</summary>
    public void SaveSettings()
    {
    }

    /// <summary>The composed screen to the host, with the cursor over it.</summary>
    public void PresentScreen()
    {
        if (_frame is null)
        {
            return;
        }

        var screen = RenderManager.Screen;
        var pixels = _frame.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = Surface555.ToXrgb(screen.Data[i]);
        }

        if (CursorManager.Visible)
        {
            var cursor = CursorManager.Current;
            int left = MousePosition.X - cursor.HotspotX;
            int top = MousePosition.Y - cursor.HotspotY;
            for (int y = 0; y < cursor.Surface.Height; y++)
            {
                for (int x = 0; x < cursor.Surface.Width; x++)
                {
                    ushort color = cursor.Surface[x, y];
                    int sx = left + x, sy = top + y;
                    if (color != 0 && sx >= 0 && sy >= 0 && sx < ScreenWidth && sy < ScreenHeight)
                    {
                        pixels[sy * ScreenWidth + sx] = Surface555.ToXrgb(color);
                    }
                }
            }
        }

        if (Host.Graphics is ITrueColorGraphicsDriver trueColor)
        {
            trueColor.Present(_frame);
        }
    }

    /// <summary>onMouseMove: the scripts' controls, then turning near the window's edges and the cursor that goes with it.</summary>
    public void OnMouseMove()
    {
        var (x, y) = MousePosition;
        Menu.OnMouseMove((x, y));
        var workingArea = RenderManager.WorkingArea;
        bool cursorWasChanged = false;

        // the horizontal position is clipped to the working window
        int clippedX = Math.Clamp(x, workingArea.Left + 1, workingArea.Right - 1);
        if (workingArea.Contains(clippedX, y) && !Menu.InMenu)
        {
            var imageCoord = RenderManager.ScreenSpaceToImageSpace(x, y);
            cursorWasChanged = ScriptManager.OnMouseMove((clippedX, y), imageCoord);
            int mspeed = ScriptManager.GetStateValue(StateKey.RotateSpeed) >> 4;
            if (mspeed <= 0)
            {
                mspeed = 25;
            }

            switch (RenderManager.RenderTable.State)
            {
                case RenderState.Panorama:
                    if (clippedX >= workingArea.Left && clippedX < workingArea.Left + RotationScreenEdgeOffset)
                    {
                        _mouseVelocity = Math.Min(RationalToInt((mspeed * (clippedX - workingArea.Left)) - (mspeed * RotationScreenEdgeOffset), RotationScreenEdgeOffset), -1);
                        CursorManager.ChangeCursor(CursorIndex.Left);
                        cursorWasChanged = true;
                    }
                    else if (clippedX <= workingArea.Right && clippedX > workingArea.Right - RotationScreenEdgeOffset)
                    {
                        _mouseVelocity = Math.Max(RationalToInt(mspeed * (clippedX - workingArea.Right + RotationScreenEdgeOffset), RotationScreenEdgeOffset), 1);
                        CursorManager.ChangeCursor(CursorIndex.Right);
                        cursorWasChanged = true;
                    }
                    else
                    {
                        _mouseVelocity = 0;
                    }

                    break;
                case RenderState.Tilt:
                    if (y >= workingArea.Top && y < workingArea.Top + RotationScreenEdgeOffset)
                    {
                        _mouseVelocity = Math.Min(RationalToInt((mspeed * (y - workingArea.Top)) - (mspeed * RotationScreenEdgeOffset), RotationScreenEdgeOffset), -1);
                        CursorManager.ChangeCursor(CursorIndex.UpArr);
                        cursorWasChanged = true;
                    }
                    else if (y <= workingArea.Bottom && y > workingArea.Bottom - RotationScreenEdgeOffset)
                    {
                        // ScummVM uses the maximum speed going down, not the setting
                        _mouseVelocity = Math.Max(RationalToInt(MaxRotationSpeed * (y - workingArea.Bottom + RotationScreenEdgeOffset), RotationScreenEdgeOffset), 1);
                        CursorManager.ChangeCursor(CursorIndex.DownArr);
                        cursorWasChanged = true;
                    }
                    else
                    {
                        _mouseVelocity = 0;
                    }

                    break;
                default:
                    _mouseVelocity = 0;
                    break;
            }
        }
        else
        {
            _mouseVelocity = 0;
        }

        if (!cursorWasChanged)
        {
            CursorManager.ChangeCursor(CursorIndex.Idle);
        }
    }

    /// <summary>ZVision::run: the game loop, one cycle per frame at most thirty frames a second.</summary>
    private async Task RunAsync()
    {
        _clockLast = Scheduler.Now;
        _lastFrameStart = Scheduler.Now;
        _fpsStart = Scheduler.Now;
        _playTimeStart = Scheduler.Now;
        while (!_quit)
        {
            // the clock, then the cursor for the item in hand, the events, turning, the scripts,
            // the menu, the subtitles, the screen
            uint deltaTime = UpdateClock();
            CursorManager.SetItemId(ScriptManager.GetStateValue(StateKey.InventoryItem));
            await ProcessEventsAsync();
            RenderManager.UpdateRotation((short)(_mouseVelocity + _keyboardVelocity) / 2);
            await ScriptManager.ProcessAsync(deltaTime);
            Menu.Process(deltaTime);
            SubtitleManager.Process((int)deltaTime);
            RenderManager.PrepareBackground();

            // the scene is composed every cycle; a render delay only holds back showing it
            RenderManager.RenderSceneToScreen();
            if (CanRender)
            {
                // the frame limiter
                var wait = _lastFrameStart + TimeSpan.FromSeconds(1.0 / FramesPerSecond) - Scheduler.Now;
                if (wait > TimeSpan.Zero)
                {
                    await Scheduler.Delay(wait);
                }
                else
                {
                    await Scheduler.Yield();
                }

                _lastFrameStart = Scheduler.Now;
                PresentScreen();
                CountFrame();
            }
            else
            {
                _frameRenderDelay--;
            }
        }
    }

    /// <summary>fpsTimer: the frames shown are counted a second at a time.</summary>
    private void CountFrame()
    {
        _renderedFrameCount++;
        if (Scheduler.Now - _fpsStart >= TimeSpan.FromSeconds(1))
        {
            _fps = _renderedFrameCount;
            _renderedFrameCount = 0;
            _fpsStart = Scheduler.Now;
        }
    }

    /// <summary>Clock::update: the milliseconds since the last cycle, less any time the clock stood still.</summary>
    private uint UpdateClock()
    {
        var now = Scheduler.Now;
        var delta = now - _clockLast;
        if (_clockPaused)
        {
            delta -= now - _clockPausedAt;
        }

        _clockLast = now;
        return delta > TimeSpan.Zero ? (uint)delta.TotalMilliseconds : 0;
    }

    /// <summary>
    /// processEvents: the host's input as ScummVM's event loop and keymap give it to the engine.
    /// The clicks go to the menu and to the scripts both, as ScummVM's do outside its widescreen
    /// layout.
    /// </summary>
    private async ValueTask ProcessEventsAsync()
    {
        while (_events.TryDequeue(out var e))
        {
            switch (e.Type)
            {
                case InputEventType.MouseDown when e.Button == MouseButton.Left:
                    CursorManager.CursorDown(true);
                    Menu.OnMouseDown((e.X, e.Y));
                    ScriptManager.SetStateValue(StateKey.LMouse, 1);
                    ScriptManager.AddEvent(e);
                    break;
                case InputEventType.MouseUp when e.Button == MouseButton.Left:
                    CursorManager.CursorDown(false);
                    await Menu.OnMouseUpAsync((e.X, e.Y));
                    ScriptManager.SetStateValue(StateKey.LMouse, 0);
                    ScriptManager.AddEvent(e);
                    break;
                case InputEventType.MouseDown when e.Button == MouseButton.Right:
                    CursorManager.CursorDown(true);
                    ScriptManager.SetStateValue(StateKey.RMouse, 1);
                    if (GameId == ZVisionGameId.Nemesis)
                    {
                        ScriptManager.InventoryCycle();
                    }

                    break;
                case InputEventType.MouseUp when e.Button == MouseButton.Right:
                    CursorManager.CursorDown(false);
                    ScriptManager.SetStateValue(StateKey.RMouse, 0);
                    break;
                case InputEventType.MouseMove:
                    OnMouseMove();
                    break;

                // the keymap's turn actions: the arrows turn a panorama left and right, a tilt up and down
                case InputEventType.KeyDown when GameKeymapEnabled && e.Key is Key.Left or Key.Right:
                    if (RenderManager.RenderTable.State == RenderState.Panorama && !e.Repeat)
                    {
                        _keyboardVelocity = (e.Key == Key.Left ? -1 : 1) * ScriptManager.GetStateValue(StateKey.KbdRotateSpeed) * 2;
                    }

                    break;
                case InputEventType.KeyDown when GameKeymapEnabled && e.Key is Key.Up or Key.Down:
                    if (RenderManager.RenderTable.State == RenderState.Tilt && !e.Repeat)
                    {
                        _keyboardVelocity = (e.Key == Key.Up ? -1 : 1) * ScriptManager.GetStateValue(StateKey.KbdRotateSpeed) * 2;
                    }

                    break;
                case InputEventType.KeyUp when GameKeymapEnabled && e.Key is Key.Left or Key.Right:
                    if (RenderManager.RenderTable.State == RenderState.Panorama)
                    {
                        _keyboardVelocity = 0;
                    }

                    break;
                case InputEventType.KeyUp when GameKeymapEnabled && e.Key is Key.Up or Key.Down:
                    if (RenderManager.RenderTable.State == RenderState.Tilt)
                    {
                        _keyboardVelocity = 0;
                    }

                    break;

                // the keymap's Ctrl+S, Ctrl+R, Ctrl+P and Ctrl+Q, and F10 for the frame rate
                case InputEventType.KeyDown when GameKeymapEnabled && (e.Modifiers & KeyModifiers.Ctrl) != 0 && e.Key is Key.S or Key.R or Key.P or Key.Q:
                    KeymapAction(e.Key);
                    break;
                case InputEventType.KeyDown when GameKeymapEnabled && e.Key == Key.F10:
                    SubtitleManager.ShowDebugMessage($"FPS: {_fps}");
                    break;
                case InputEventType.KeyDown:
                    {
                        byte vkKey = GetZVisionKey(e.Key);
                        ScriptManager.SetStateValue(StateKey.KeyPress, vkKey);
                        ScriptManager.AddEvent(e);
                        CheatCodes(vkKey);
                        break;
                    }

                case InputEventType.KeyUp:
                    ScriptManager.AddEvent(e);
                    break;
            }
        }
    }

    /// <summary>
    /// The save, restore, preferences and quit keys, when the menu bar has them enabled. Quitting
    /// does not ask, as ScummVM's does not unless its confirm_exit setting is on.
    /// </summary>
    private void KeymapAction(Key key)
    {
        switch (key)
        {
            case Key.S when Menu.GetEnable(MenuManager.MainMenuSave):
                ScriptManager.ChangeLocation(new Location('g', 'j', 's', 'e'));
                break;
            case Key.R when Menu.GetEnable(MenuManager.MainMenuLoad):
                ScriptManager.ChangeLocation(new Location('g', 'j', 'r', 'e'));
                break;
            case Key.P when Menu.GetEnable(MenuManager.MainMenuPrefs):
                ScriptManager.ChangeLocation(new Location('g', 'j', 'p', 'e'));
                break;
            case Key.Q when Menu.GetEnable(MenuManager.MainMenuExit):
                Quit();
                break;
        }
    }

    /// <summary>cheatCodes: the original games' typed cheats that move the player, set state or show a message.</summary>
    private void CheatCodes(byte key)
    {
        var location = ScriptManager.CurrentLocation;
        if (location.World == 'g' && location.Room == 'j')
        {
            // not in the game's menus
            return;
        }

        Array.Copy(_cheatBuffer, 1, _cheatBuffer, 0, KeyBufferSize - 1);
        _cheatBuffer[KeyBufferSize - 1] = key;

        if (GameId == ZVisionGameId.GrandInquisitor)
        {
            if (CheckCode("IMNOTDEAF"))
            {
                SubtitleManager.ShowDebugMessage("IMNOTDEAF cheat or debug, not implemented");
            }

            if (CheckCode("3100OPB"))
            {
                ShowLocation();
            }

            if (CheckCode("KILLMENOW"))
            {
                ScriptManager.ChangeLocation(new Location('g', 'j', 'd', 'e'));
                ScriptManager.SetStateValue(2201, 35);
            }

            if (CheckCode("MIKESPANTS"))
            {
                ScriptManager.ChangeLocation(new Location('g', 'j', 't', 'm'));
            }
        }
        else if (GameId == ZVisionGameId.Nemesis)
        {
            if (CheckCode("CHLOE"))
            {
                ScriptManager.ChangeLocation(new Location('t', 'm', '2', 'g'));
                ScriptManager.SetStateValue(224, 1);
            }

            if (CheckCode("77MASSAVE"))
            {
                ShowLocation();
            }

            if (CheckCode("IDKFA"))
            {
                ScriptManager.ChangeLocation(new Location('t', 'w', '3', 'f'));
                ScriptManager.SetStateValue(249, 1);
            }

            if (CheckCode("309NEWDORMA"))
            {
                ScriptManager.ChangeLocation(new Location('g', 'j', 'g', 'j'));
            }

            if (CheckCode("HELLOSAILOR"))
            {
                if (ZorkRaw.Open(this, location.Is("vb10") ? "v000hpta.raw" : "v000hnta.raw", loop: false) is { } stream)
                {
                    if (_cheatSound is null)
                    {
                        _cheatSound = new AudioChannel(Mixer.SampleRate);
                        Mixer.Add(_cheatSound);
                    }

                    _cheatSound.Play(stream);
                }
            }
        }

        if (CheckCode("FRAME"))
        {
            SubtitleManager.ShowDebugMessage($"FPS: {_fps}");
        }

        if (CheckCode("COMPUTERARCH"))
        {
            SubtitleManager.ShowDebugMessage("COMPUTERARCH: var-viewer not implemented");
        }

        // XYZZY switches the GOxxxx cheat, which goes to any location
        if (CheckCode("XYZZY"))
        {
            ScriptManager.SetStateValue(StateKey.DebugCheats, 1 - ScriptManager.GetStateValue(StateKey.DebugCheats));
        }

        if (ScriptManager.GetStateValue(StateKey.DebugCheats) == 1 && CheckCode("GO????"))
        {
            ScriptManager.ChangeLocation(new Location((char)BufferedKey(3), (char)BufferedKey(2), (char)BufferedKey(1), (char)BufferedKey(0)));
        }

        // "?" or "/" in the temple shows the Venus screen
        if (ScriptManager.GetStateValue(StateKey.VenusEnable) == 1 && BufferedKey(0) == 0xBF && ScriptManager.GetStateValue(StateKey.World) == 't')
        {
            ScriptManager.ChangeLocation(new Location('g', 'j', 'h', 'e'));
        }
    }

    private void ShowLocation()
        => SubtitleManager.ShowDebugMessage($"Current location: {(char)ScriptManager.GetStateValue(StateKey.World)}{(char)ScriptManager.GetStateValue(StateKey.Room)}{(char)ScriptManager.GetStateValue(StateKey.Node)}{(char)ScriptManager.GetStateValue(StateKey.View)}");

    private bool CheckCode(string code)
    {
        if (code.Length > KeyBufferSize)
        {
            return false;
        }

        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] != _cheatBuffer[KeyBufferSize - code.Length + i] && code[i] != '?')
            {
                return false;
            }
        }

        return true;
    }

    private byte BufferedKey(int pos) => pos >= KeyBufferSize ? (byte)0 : _cheatBuffer[KeyBufferSize - pos - 1];

    /// <summary>getZvisionKey: the Windows virtual key code the scripts compare KeyPress with.</summary>
    private static byte GetZVisionKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (byte)(0x41 + (key - Key.A)),
        >= Key.D0 and <= Key.D9 => (byte)(0x30 + (key - Key.D0)),
        >= Key.F1 and <= Key.F15 => (byte)(0x70 + (key - Key.F1)),
        >= Key.Keypad0 and <= Key.Keypad9 => (byte)(0x60 + (key - Key.Keypad0)),
        Key.Backspace => 0x8,
        Key.Tab => 0x9,
        Key.Clear => 0xC,
        Key.Return => 0xD,
        Key.CapsLock => 0x14,
        Key.Escape => 0x1B,
        Key.Space => 0x20,
        Key.PageUp => 0x21,
        Key.PageDown => 0x22,
        Key.End => 0x23,
        Key.Home => 0x24,
        Key.Left => 0x25,
        Key.Up => 0x26,
        Key.Right => 0x27,
        Key.Down => 0x28,
        Key.Insert => 0x2D,
        Key.Delete => 0x2E,
        Key.KeypadMultiply => 0x6A,
        Key.KeypadPlus => 0x6B,
        Key.KeypadMinus => 0x6D,
        Key.KeypadPeriod => 0x6E,
        Key.KeypadDivide => 0x6F,
        Key.NumLock => 0x90,
        Key.ScrollLock => 0x91,
        Key.LeftShift => 0xA0,
        Key.RightShift => 0xA1,
        Key.LeftCtrl => 0xA2,
        Key.RightCtrl => 0xA3,
        Key.LeftBracket => 0xDB,
        Key.RightBracket => 0xDD,
        Key.Semicolon => 0xBA,
        Key.Backslash => 0xDC,
        Key.Quote => 0xDE,
        Key.Slash => 0xBF,
        Key.Backquote => 0xC0,
        Key.Comma => 0xBC,
        Key.Period => 0xBE,
        Key.Minus => 0xBD,
        Key.Plus => 0xBB,
        _ => 0,
    };

    /// <summary>Common::Rational(a, b).toInt(): the exact quotient, rounded toward zero once.</summary>
    private static int RationalToInt(int numerator, int denominator) => numerator / denominator;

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
