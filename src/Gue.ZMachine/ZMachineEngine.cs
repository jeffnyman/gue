using Gue.Core.Graphics;
using Gue.Core.Hosting;
using Gue.Core.Input;
using Gue.Core.Storage;
using Gue.ZMachine.Blorb;
using Gue.ZMachine.Detection;
using Gue.ZMachine.Execution;
using Gue.ZMachine.Graphics;
using Gue.ZMachine.Input;
using Gue.ZMachine.Screen;
using Gue.ZMachine.Text;

namespace Gue.ZMachine;

/// <summary>
/// Plays a Z-code story: Rezrov's interpreter, its waits for the player awaited through a
/// <see cref="FrameScheduler"/> and given the player's keys by the tick (<see cref="TickInput"/>),
/// on the screen Rezrov's graphical program draws (<see cref="ScreenPainter"/>). No thread is
/// started, so the engine plays wherever the host can tick it, a browser page included.
/// </summary>
/// <remarks>
/// <para>
/// Keys come from the keyboard, and the line being typed is edited and echoed on the screen by
/// <see cref="BufferedInput"/>, as in Rezrov. <see cref="Type"/> queues commands as a test or a
/// script types them: a key at a time, with the return, and with any [MORE] in the way dismissed
/// first. Saves are Quetzal files in the host's save store, named at the game's own prompt
/// (<see cref="SaveFiles"/>).
/// </para>
/// <para>
/// [zm 8.4.1] A [MORE] does not stop the interpreter: the screen as it stands, prompt and all, is
/// kept as a page, and the game prints on to its next wait for the player. The pages, and the
/// title screen, are then shown one at a time, each until a key, before any key reaches the game,
/// which is what the player would have seen had the game stopped at each.
/// </para>
/// <para>
/// With <see cref="TextOnly"/> there is no screen: the game's text goes to
/// <see cref="Transcript"/> as Rezrov's <c>--run</c> writes it, each command echoed after its
/// prompt.
/// </para>
/// </remarks>
internal sealed class ZMachineEngine(IHost host, IGameContainer game, ZMachineDetectedGame detected) : Engine(host, game, detected)
{
    /// <summary>The grid the game is laid out in, before version 6: the PC's 80 by 25.</summary>
    public const int Columns = 80;

    public const int Rows = 25;

    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 60);

    /// <summary>Two clicks on one cell this close together are a double click.</summary>
    private static readonly TimeSpan DoubleClickTime = TimeSpan.FromMilliseconds(500);

    private readonly StringWriter _transcript = new() { NewLine = "\n" };
    private readonly Queue<string> _commands = new();
    private readonly Queue<ushort> _textKeys = new();
    private readonly FrameScheduler _scheduler = new();
    private readonly Queue<Page> _pages = new();
    private TickInput? _ticked;
    private Task? _run;
    private Exception? _failure;
    private UnicodeTranslationTable? _extraCharacters;
    private Interpreter? _interpreter;
    private BufferedScreen? _screen;
    private BufferedInput? _input;
    private ScreenPainter? _painter;
    private Surface32? _frame;
    private bool _dirty = true;
    private TimeSpan _clock;
    private (TimeSpan At, int Column, int Row)? _lastClick;
    private BlorbPictures? _pictures;
    private readonly Dictionary<(int Number, byte[]? Palette), Pixels?> _decoded = [];
    private bool _unitsArePixels;

    public new ZMachineDetectedGame Detected => detected;

    /// <summary>No screen: the text goes to <see cref="Transcript"/>. Set before initialising.</summary>
    public bool TextOnly { get; init; }

    /// <summary>With <see cref="TextOnly"/>, everything the game has printed, in the order printed.</summary>
    public string Transcript => _transcript.ToString();

    /// <summary>The interpreter, once initialised.</summary>
    public Interpreter Interpreter => _interpreter ?? throw new InvalidOperationException("The engine is not initialised.");

    /// <summary>The screen the game is laid out on, or null with <see cref="TextOnly"/>.</summary>
    public BufferedScreen? Screen => _screen;

    /// <summary>What the interpreter waits for between ticks.</summary>
    public InterpreterWait Waiting => _run is { IsCompleted: true } ? InterpreterWait.Ended : _ticked?.Waiting ?? InterpreterWait.None;

    /// <summary>The error the interpreter stopped on, or null.</summary>
    public Exception? Failure => _failure;

    /// <summary>Whether the title screen is up, waiting for a key, in place of the game's screen.</summary>
    public bool IsShowingTitle => _pages.TryPeek(out var page) && page.IsTitle;

    /// <summary>Whether a page is up behind a [MORE], waiting for a key.</summary>
    public bool IsShowingMore => _pages.TryPeek(out var page) && !page.IsTitle;

    /// <summary>
    /// The screen's rows as text, top to bottom, without trailing spaces, as the player sees them:
    /// the page behind a [MORE] while one is up, and none behind the title screen.
    /// </summary>
    public IReadOnlyList<string> ScreenText()
    {
        if (_pages.TryPeek(out var page))
        {
            return page.Rows;
        }

        var screen = _screen ?? throw new InvalidOperationException("A text-only engine has no screen.");
        return LiveText(screen);
    }

    private static List<string> LiveText(BufferedScreen screen)
    {
        lock (screen.Sync)
        {
            return [.. Enumerable.Range(0, screen.Height).Select(row => screen.Buffer.RowText(row).TrimEnd())];
        }
    }

    public override void Initialize()
    {
        var memory = new ZMemory(Game.ReadAllBytes(detected.StoryFile));
        var header = new StoryHeader(memory);
        _extraCharacters = UnicodeTranslationTable.ForStory(header, memory);

        // [zm 2.4] the host's seed makes the game's random numbers the same every run
        var random = Host.RandomSeed is { } seed ? new RandomGenerator(seed) : new RandomGenerator();

        if (TextOnly)
        {
            // a command is echoed into the transcript after its prompt, as Rezrov's --run echoes
            // the commands it reads from a pipe
            var echo = new TextWriterOutput(_transcript, header, memory);
            _ticked = new TickInput(_scheduler, _extraCharacters)
            {
                Echo = typed =>
                {
                    foreach (var zscii in typed)
                    {
                        echo.Print(zscii);
                    }

                    echo.Print(Zscii.Newline);
                },
            };
            _interpreter = new Interpreter(memory, new TextWriterScreen(_transcript), _ticked, random);
        }
        else
        {
            _ticked = new TickInput(_scheduler, _extraCharacters)
            {
                IsShowingPage = () => _pages.Count > 0,
                TakeDownPage = () =>
                {
                    _pages.Dequeue();
                    _dirty = true;
                },
            };
            _painter = new ScreenPainter();
            _unitsArePixels = header.Version == ZMachineVersion.V6;
            _screen = new BufferedScreen(
                Columns,
                Rows,
                cursorStartsAtBottom: header.Version <= ZMachineVersion.V4,
                repaint: () => _dirty = true,
                pause: KeepPage,
                // [zm 8.8.1] a version 6 game measures in units, and a unit here is a pixel: a
                // character is the cell's size in them, which is what the pictures are scaled by
                fontWidth: _unitsArePixels ? _painter.CellWidth : 1,
                fontHeight: _unitsArePixels ? _painter.CellHeight : 1,
                // [zm 16] font 3 and [zm 8.8.6] pictures are drawn, as in Rezrov's graphical
                // program: Beyond Zork then draws its map and frames in character graphics
                capabilities: ScreenCapabilities.StatusLine | ScreenCapabilities.UpperWindow
                    | ScreenCapabilities.Colors | ScreenCapabilities.Bold | ScreenCapabilities.Italic
                    | ScreenCapabilities.FixedPitch | ScreenCapabilities.FixedGrid
                    | ScreenCapabilities.CharacterGraphicsFont | ScreenCapabilities.Pictures,
                foreground: ScreenColor.White,
                background: ScreenColor.Black);
            _input = _unitsArePixels
                ? new BufferedInput(_screen, _painter.CellWidth, _painter.CellHeight, _ticked)
                : new BufferedInput(_screen, keys: _ticked);
            var files = new SaveFiles(_screen, _input, () => _interpreter!.Display, Host.Saves, detected.GameId);
            _interpreter = new Interpreter(memory, _screen, _input, random, files);

            var (width, height) = _painter.Size(Columns, Rows);
            _frame = new Surface32(width, height);
            Host.Graphics.SetMode(width, height);
        }

        if (detected.BlorbFile is { } blorb)
        {
            try
            {
                var resources = BlorbFile.Read(Game.ReadAllBytes(blorb));
                _interpreter.UseResources(resources);
                if (!TextOnly)
                {
                    _pictures = BlorbPictures.From(resources);
                    ShowTitleScreen(header, _pictures);
                }
            }
            catch (InvalidDataException e)
            {
                // [blorb 6] complain, then carry on without it
                Host.Log.Warning("zmachine", $"Ignoring {blorb}: {e.Message}");
            }
        }

        Host.Graphics.SetTitle(detected.Title);
    }

    /// <summary>Queues a command, to be typed when the game next waits for the player.</summary>
    public void Type(string command) => _commands.Enqueue(command);

    public override TickResult Tick(TimeSpan elapsed)
    {
        var input = _ticked ?? throw new InvalidOperationException("The engine is not initialised.");

        // the interpreter is resumed from here, on this call, whatever context the host ticks in
        using var noContext = NoSynchronizationContext.Enter();
        _clock += elapsed;

        while (Host.Input.TryRead(out var given))
        {
            if (given.Type == InputEventType.Quit)
            {
                return TickResult.Quit;
            }

            if (given.Type == InputEventType.KeyDown && TextOnly is false && ZsciiOf(given) is { } zscii)
            {
                input.Add(new KeyPress(zscii, null, null));
            }
            else if (given.Type == InputEventType.MouseDown && TextOnly is false)
            {
                Click(input, given);
            }
        }

        if (_run is null)
        {
            // the interpreter runs until it first waits for the player, and is picked up from there
            _scheduler.Advance(_clock);
            _run = RunAsync();
        }

        if (TextOnly)
        {
            RunText(input);
        }
        else
        {
            RunScreen(input);
        }

        if (!_run.IsCompleted)
        {
            return TickResult.After(Frame);
        }

        if (_failure is { } failure)
        {
            Host.Log.Error("zmachine", $"Stopped after {Interpreter.InstructionsExecuted} instructions: {failure.Message}");
        }

        return TickResult.Quit;
    }

    public override void Dispose()
    {
        // whatever the game still held back for its transcript is written, as when it quits
        if (_run is { IsCompleted: false })
        {
            _interpreter?.Streams.Flush();
        }

        _transcript.Dispose();
        base.Dispose();
    }

    // the game from its first instruction to the end, waiting for the player through the scheduler
    private async Task RunAsync()
    {
        try
        {
            await Interpreter.RunAsync();
        }
        catch (Exception e)
        {
            _failure = e;
        }
        finally
        {
            Interpreter.Streams.Flush();
        }
    }

    // without a screen: every queued command is given whole; a game reading keys gets them one by one
    private void RunText(TickInput input)
    {
        while (true)
        {
            _scheduler.Advance(_clock);
            if (_run!.IsCompleted)
            {
                break;
            }

            if (input.Waiting == InterpreterWait.Line && _commands.TryDequeue(out var command))
            {
                input.GiveLine(command);
            }
            else if (input.Waiting == InterpreterWait.Key && (_textKeys.Count > 0 || Spell(_textKeys)))
            {
                input.GiveKey(_textKeys.Dequeue());
            }
            else
            {
                break;
            }
        }
    }

    // with a screen: the interpreter takes the keys given, and a queued command is typed in when it
    // waits with nothing else given; [zm 10.5.3] a timed wait runs out by the scheduler's clock
    private void RunScreen(TickInput input)
    {
        while (true)
        {
            _scheduler.Advance(_clock);
            if (_run!.IsCompleted || input.Waiting != InterpreterWait.Keys || input.Pending > 0 || _commands.Count == 0)
            {
                break;
            }

            // a [MORE] page or the title screen in the way of a script is taken down, as a player
            // would, before the command
            if (_pages.Count > 0)
            {
                input.Add(new KeyPress(Zscii.Space, null, null));
                continue;
            }

            if (_input!.IsReadingLine)
            {
                // a command at the prompt is typed in and entered whole
                input.Add(new KeyPress(0, null, _commands.Dequeue()));
                continue;
            }

            // a key the game reads: an empty command is the return, one of one character
            // that key, and a longer one its characters and the return
            var keys = new Queue<ushort>();
            Spell(keys);
            foreach (var key in keys.Count == 2 ? keys.Take(1) : keys)
            {
                input.Add(new KeyPress(key, null, null));
            }
        }

        if (_dirty && _frame is not null && Host.Graphics is ITrueColorGraphicsDriver display)
        {
            if (_pages.TryPeek(out var page))
            {
                display.Present(page.Frame);
            }
            else
            {
                _painter!.Paint(_frame, _screen!, null, Picture);
                display.Present(_frame);
            }

            _dirty = false;
        }
    }

    // [zm 8.4.1] the screen as it stands, [MORE] and all, kept to be shown until a key takes it down
    private void KeepPage()
    {
        var frame = new Surface32(_frame!.Width, _frame.Height);
        _painter!.Paint(frame, _screen!, null, Picture);
        _pages.Enqueue(new Page(frame, LiveText(_screen!), IsTitle: false));
        _dirty = true;
    }

    /// <summary>
    /// The title screen of the one story before version 6 with one, Beyond Zork's: the picture
    /// fills the window until the player presses a key, before the game's first instruction and
    /// again on a restart, as Rezrov's graphical program shows it.
    /// </summary>
    private void ShowTitleScreen(StoryHeader header, BlorbPictures pictures)
    {
        int number = TitleScreen.Picture(header);
        if (number == 0 || !pictures.Contains(number) || pictures.Decode(number) is not { } picture)
        {
            return;
        }

        // the picture is kept as a page of its own, ahead of anything the game prints behind it
        Interpreter.ShowTitle = _ =>
        {
            var frame = new Surface32(_frame!.Width, _frame.Height);
            _painter!.Paint(frame, _screen!, picture, Picture);
            _pages.Enqueue(new Page(frame, [.. Enumerable.Repeat(string.Empty, Rows)], IsTitle: true));
            _dirty = true;
        };
    }

    /// <summary>
    /// [zm 10.3] A press of a mouse button on a cell, as the single or double click character with
    /// the cell's position, counted from one, and the buttons held.
    /// </summary>
    private void Click(TickInput keys, InputEvent input)
    {
        int column = (input.X - ScreenPainter.Padding) / _painter!.CellWidth;
        int row = (input.Y - ScreenPainter.Padding) / _painter.CellHeight;
        if (input.X < ScreenPainter.Padding || input.Y < ScreenPainter.Padding || column >= Columns || row >= Rows)
        {
            return;
        }

        // [zm op:read_mouse] the primary button is bit 0, the secondary bit 1 and the middle bit 2
        int buttons = input.Button switch
        {
            MouseButton.Right => 2,
            MouseButton.Middle => 4,
            _ => 1,
        };
        bool twice = _lastClick is var (at, lastColumn, lastRow) && lastColumn == column && lastRow == row && _clock - at <= DoubleClickTime;
        _lastClick = twice ? null : (_clock, column, row);
        // [zm 10.3.2] in units: cells before version 6, pixels in it
        var click = _unitsArePixels
            ? new MouseClick(input.X - ScreenPainter.Padding + 1, input.Y - ScreenPainter.Padding + 1, buttons)
            : new MouseClick(column + 1, row + 1, buttons);
        keys.Add(new KeyPress(twice ? Zscii.DoubleClick : Zscii.SingleClick, click, null));
    }

    // a picture of the Blorb's, decoded once for each palette it is drawn in
    private Pixels? Picture(int number, byte[]? palette)
    {
        if (!_decoded.TryGetValue((number, palette), out var pixels))
        {
            pixels = _pictures?.Decode(number, palette);
            _decoded[(number, palette)] = pixels;
        }

        return pixels;
    }

    // the next queued command as keys, ending with its return; false with none queued
    private bool Spell(Queue<ushort> keys)
    {
        if (!_commands.TryDequeue(out var command))
        {
            return false;
        }

        foreach (var character in command)
        {
            if (Zscii.FromUnicode(character, _extraCharacters!) is { } zscii)
            {
                keys.Enqueue(zscii);
            }
        }

        keys.Enqueue(Zscii.Newline);
        return true;
    }

    /// <summary>[zm 10.7] The ZSCII code a key reads as, or null for one with none.</summary>
    private static ushort? ZsciiOf(InputEvent input) => input.Key switch
    {
        Key.Return => Zscii.Newline,
        Key.Backspace or Key.Delete => Zscii.Delete,
        Key.Escape => Zscii.Escape,
        Key.Up => Zscii.CursorUp,
        Key.Down => Zscii.CursorDown,
        Key.Left => Zscii.CursorLeft,
        Key.Right => Zscii.CursorRight,
        >= Key.F1 and <= Key.F12 => (ushort)(Zscii.F1 + (input.Key - Key.F1)),
        _ when input.Ascii is >= ' ' and <= '~' => input.Ascii,
        _ => null,
    };

    /// <summary>
    /// A screen kept until a key takes it down, with its rows as text: a page behind a [MORE], or
    /// the title screen, whose rows are blank.
    /// </summary>
    private sealed record Page(Surface32 Frame, IReadOnlyList<string> Rows, bool IsTitle);
}
